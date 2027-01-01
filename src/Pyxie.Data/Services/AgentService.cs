using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Pyxie.Data.Entities;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Internal;
using Pyxie.Data.Services.ReadModels;
using Pyxie.Data.Services.Results;

namespace Pyxie.Data.Services;

/// <summary>Default <see cref="IAgentService"/> backed by <see cref="ProjectDbContext"/>.</summary>
public sealed class AgentService : IAgentService
{
	private const string NotFoundMessage = "Agent not found.";

	private readonly IDbContextFactory<ProjectDbContext> _contextFactory;
	private readonly TimeProvider _timeProvider;

	/// <summary>Initializes a new instance of the <see cref="AgentService"/> class.</summary>
	/// <param name="contextFactory">The factory used to create a short-lived context per operation.</param>
	/// <param name="timeProvider">The clock that stamps the cards whose agent references are cleared.</param>
	public AgentService(IDbContextFactory<ProjectDbContext> contextFactory, TimeProvider timeProvider)
	{
		_contextFactory = contextFactory;
		_timeProvider = timeProvider;
	}

	/// <inheritdoc/>
	public async Task<IReadOnlyList<Agent>> ListAsync(CancellationToken cancellationToken)
	{
		await using ProjectDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

		return await context.Agents
			.AsNoTracking()
			.OrderBy(agent => agent.Name)
			.ThenBy(agent => agent.Id)
			.ToListAsync(cancellationToken);
	}

	/// <inheritdoc/>
	public async Task<ServiceResult<Agent>> CreateAsync(AgentInput input, CancellationToken cancellationToken)
	{
		AgentInput normalized = AgentInputRules.Normalize(input);
		if (AgentInputRules.Validate(normalized) is string inputError)
		{
			return ServiceResult<Agent>.Failure(inputError);
		}

		string name = normalized.Name;

		await using ProjectDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

		if (await IsNameTakenAsync(context, name, null, cancellationToken))
		{
			return ServiceResult<Agent>.Failure(DuplicateMessage(name));
		}

		if (await RoleRefusalAsync(context, input, null, cancellationToken) is string refusal)
		{
			return ServiceResult<Agent>.Failure(refusal);
		}

		// Every return before the commit rolls back, so a refused agent leaves no row behind.
		await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

		Agent agent = new();
		AgentStore.Apply(agent, normalized);
		context.Agents.Add(agent);
		if (await TrySaveAsync(context, input, name, null, cancellationToken) is string raced)
		{
			return ServiceResult<Agent>.Failure(raced);
		}

		// The check made before the transaction cannot stop two callers that pass it together, so it is made again after the write, where it sees what the other caller committed.
		if (await RoleRefusalAsync(context, input, agent.Id, cancellationToken) is string concurrent)
		{
			return ServiceResult<Agent>.Failure(concurrent);
		}

		await transaction.CommitAsync(cancellationToken);

		return ServiceResult<Agent>.Success(agent);
	}

	/// <inheritdoc/>
	public Task<ServiceResult<Agent>> UpdateAsync(int id, AgentInput input, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken) => UpdateIfCurrentAsync(id, input, null, challengerRemoval, cancellationToken);

	/// <inheritdoc/>
	public async Task<ServiceResult<Agent>> UpdateIfCurrentAsync(int id, AgentInput input, string? expectedRevision, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken)
	{
		AgentInput normalized = AgentInputRules.Normalize(input);
		if (AgentInputRules.Validate(normalized) is string inputError)
		{
			return ServiceResult<Agent>.Failure(inputError);
		}

		string name = normalized.Name;

		await using ProjectDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
		await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

		Agent? agent = await context.Agents.FirstOrDefaultAsync(existing => existing.Id == id, cancellationToken);
		if (agent is null)
		{
			return ServiceResult<Agent>.Failure(NotFoundMessage);
		}

		if (expectedRevision is not null && expectedRevision != SettingsRevision.Of(agent))
		{
			return ServiceResult<Agent>.Failure(SettingsRevision.ChangedMessage);
		}

		if (await IsNameTakenAsync(context, name, id, cancellationToken))
		{
			return ServiceResult<Agent>.Failure(DuplicateMessage(name));
		}

		if (await RoleRefusalAsync(context, input, id, cancellationToken) is string refusal)
		{
			return ServiceResult<Agent>.Failure(refusal);
		}

		// Only one agent has the role, so an agent that drops it leaves the project without a challenger. Before the other roles, so no card has changed when what was confirmed is compared.
		if (agent.CanChallenge && !input.CanChallenge && await AgentStore.LoseChallengerAsync(context, agent, challengerRemoval, _timeProvider.GetUtcNow().UtcDateTime, cancellationToken) is { Succeeded: false, Error: string kept } refused)
		{
			return ServiceResult<Agent>.Failure(kept, refused.Refusal);
		}

		if (!input.CanWork || !input.CanReview)
		{
			(int working, int reviewing, _) = await AgentStore.ReleaseAsync(context, id, releaseWorker: !input.CanWork, releaseReviewer: !input.CanReview, _timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
			if (working > 0)
			{
				return ServiceResult<Agent>.Failure(AgentStore.KeepWorkerRefusal(agent.Name, working));
			}

			if (reviewing > 0)
			{
				return ServiceResult<Agent>.Failure(AgentStore.KeepReviewerRefusal(agent.Name, reviewing));
			}
		}

		AgentStore.Apply(agent, normalized);
		if (await TrySaveAsync(context, input, name, id, cancellationToken) is string raced)
		{
			return ServiceResult<Agent>.Failure(raced);
		}

		// The check made before the transaction cannot stop two callers that pass it together, so it is made again after the write, where it sees what the other caller committed.
		if (await RoleRefusalAsync(context, input, id, cancellationToken) is string concurrent)
		{
			return ServiceResult<Agent>.Failure(concurrent);
		}

		await transaction.CommitAsync(cancellationToken);

		return ServiceResult<Agent>.Success(agent);
	}

	/// <inheritdoc/>
	public async Task<ServiceResult> SetMergeAgentAsync(int? agentId, CancellationToken cancellationToken)
	{
		await using ProjectDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

		// Every return before the commit rolls back, so a missing agent leaves the current merge agent in place.
		await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

		// The role is cleared first, as the transaction's first write, which takes the database's write lock: the unique index on the merge role checks each row as it is written, so the new merge agent can only be written once no other agent has the role, and no other caller can slip in between the two writes.
		await AgentStore.ClearMergeRoleExceptAsync(context, agentId, cancellationToken);

		if (agentId is int id && await context.Agents.Where(agent => agent.Id == id).ExecuteUpdateAsync(changes => changes.SetProperty(agent => agent.CanMerge, true), cancellationToken) == 0)
		{
			return ServiceResult.Failure(NotFoundMessage);
		}

		await transaction.CommitAsync(cancellationToken);

		return ServiceResult.Success();
	}

	/// <inheritdoc/>
	public async Task<ServiceResult> SetChallengerAsync(int? agentId, int? expectedChallengerId, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken)
	{
		await using ProjectDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

		// Every return before the commit rolls back, so a missing agent or a card that must be challenged leaves the current challenger and every card in place.
		await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

		// The agent the caller expects is the only one that gives the role up. Cleared first, as in SetMergeAgentAsync, so whoever still has the role after this write would lose it without the caller knowing.
		bool taken = expectedChallengerId is int expectedId && expectedId != agentId && await AgentStore.ClearChallengerRoleAsync(context, expectedId, cancellationToken);
		if (await FindChallengerAsync(context, cancellationToken) is Agent other && other.Id != agentId)
		{
			return ServiceResult.Failure(AgentStore.OtherChallengerRefusal(other.Name), ServiceRefusal.ChallengerRemovalNotConfirmed);
		}

		if (agentId is int id)
		{
			// The project has a challenger again at once, so no card changes.
			if (await context.Agents.Where(agent => agent.Id == id).ExecuteUpdateAsync(changes => changes.SetProperty(agent => agent.CanChallenge, true), cancellationToken) == 0)
			{
				return ServiceResult.Failure(NotFoundMessage);
			}
		}
		else if (taken && await AgentStore.LoseChallengerAsync(context, await context.Agents.AsNoTracking().FirstAsync(agent => agent.Id == expectedChallengerId, cancellationToken), challengerRemoval, _timeProvider.GetUtcNow().UtcDateTime, cancellationToken) is { Succeeded: false } refused)
		{
			return refused;
		}

		await transaction.CommitAsync(cancellationToken);

		return ServiceResult.Success();
	}

	/// <inheritdoc/>
	public async Task<ServiceResult<ChallengerRemoval>> PreviewClearingChallengerAsync(int agentId, CancellationToken cancellationToken)
	{
		await using ProjectDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

		// Cards that must always be challenged hold on to the challenger, so they say nothing about an agent that is not it.
		Agent? challenger = await FindChallengerAsync(context, cancellationToken);
		if (challenger?.Id == agentId && await AgentStore.CountAlwaysChallengedAsync(context, cancellationToken) is int challenged and > 0)
		{
			return ServiceResult<ChallengerRemoval>.Failure(AgentStore.KeepChallengerRefusal(challenger.Name, challenged));
		}

		return ServiceResult<ChallengerRemoval>.Success(await AgentStore.ReadChallengerRemovalAsync(context, agentId, challenger, cancellationToken));
	}

	/// <inheritdoc/>
	public Task<ServiceResult> DeleteAsync(int id, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken) => DeleteIfCurrentAsync(id, null, challengerRemoval, cancellationToken);

	/// <inheritdoc/>
	public async Task<ServiceResult> DeleteIfCurrentAsync(int id, string? expectedRevision, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken)
	{
		await using ProjectDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
		await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

		Agent? agent = await context.Agents.FirstOrDefaultAsync(existing => existing.Id == id, cancellationToken);
		if (agent is null)
		{
			return ServiceResult.Failure(NotFoundMessage);
		}

		if (expectedRevision is not null && expectedRevision != SettingsRevision.Of(agent))
		{
			return ServiceResult.Failure(SettingsRevision.ChangedMessage);
		}

		// Before the other roles, as in UpdateIfCurrentAsync.
		if (agent.CanChallenge && await AgentStore.LoseChallengerAsync(context, agent, challengerRemoval, _timeProvider.GetUtcNow().UtcDateTime, cancellationToken) is { Succeeded: false } refused)
		{
			return refused;
		}

		// The foreign keys would also set these to null; releasing explicitly keeps the behavior independent of provider FK enforcement and advances each card's version.
		(int working, int reviewing, int cards) = await AgentStore.ReleaseAsync(context, id, releaseWorker: true, releaseReviewer: true, _timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
		if (cards > 0)
		{
			return ServiceResult.Failure(AgentStore.DeleteRefusal(agent.Name, working, reviewing, cards));
		}

		context.Agents.Remove(agent);
		await context.SaveChangesAsync(cancellationToken);
		await transaction.CommitAsync(cancellationToken);

		return ServiceResult.Success();
	}

	private static Task<Agent?> FindChallengerAsync(ProjectDbContext context, CancellationToken cancellationToken)
	{
		return context.Agents.AsNoTracking().FirstOrDefaultAsync(agent => agent.CanChallenge, cancellationToken);
	}

	private static string DuplicateMessage(string name)
	{
		return $"An agent named '{name}' already exists.";
	}

	// A concurrent writer can win between the checks and the save; a unique index (the name's, or one that allows a single agent in a role) then rejects this write, which is reported as the refusal it stands for. Any other failure is not ours to report.
	private static async Task<string?> TrySaveAsync(ProjectDbContext context, AgentInput input, string name, int? excludedId, CancellationToken cancellationToken)
	{
		try
		{
			await context.SaveChangesAsync(cancellationToken);

			return null;
		}
		catch (DbUpdateException)
		{
			if (await IsNameTakenAsync(context, name, excludedId, cancellationToken))
			{
				return DuplicateMessage(name);
			}

			if (await RoleRefusalAsync(context, input, excludedId, cancellationToken) is string refusal)
			{
				return refusal;
			}

			throw;
		}
	}

	// At most one agent of the project resolves merge conflicts and at most one challenges cards, because the pipeline sends every conflict and every challenge to that one agent.
	private static async Task<string?> RoleRefusalAsync(ProjectDbContext context, AgentInput input, int? excludedId, CancellationToken cancellationToken)
	{
		IQueryable<Agent> others = context.Agents.AsNoTracking().Where(agent => agent.Id != excludedId).OrderBy(agent => agent.Id);

		if (input.CanMerge && await others.Where(agent => agent.CanMerge).Select(agent => agent.Name).FirstOrDefaultAsync(cancellationToken) is string merger)
		{
			return $"Agent '{merger}' already resolves merge conflicts. Only one agent can.";
		}

		if (input.CanChallenge && await others.Where(agent => agent.CanChallenge).Select(agent => agent.Name).FirstOrDefaultAsync(cancellationToken) is string challenger)
		{
			return $"Agent '{challenger}' already challenges cards. Only one agent can.";
		}

		return null;
	}

	private static async Task<bool> IsNameTakenAsync(ProjectDbContext context, string name, int? excludedId, CancellationToken cancellationToken)
	{
		List<string> otherNames = await context.Agents
			.AsNoTracking()
			.Where(agent => agent.Id != excludedId)
			.Select(agent => agent.Name)
			.ToListAsync(cancellationToken);

		return InputRules.ContainsName(otherNames, name);
	}
}
