using Microsoft.EntityFrameworkCore;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.ReadModels;
using Pyxie.Data.Services.Results;
using Pyxie.Data.Services.Rules;

namespace Pyxie.Data.Services.Internal;

/// <summary>Owns how agents are written within a caller's context and transaction: what an agent's fields become, how finished cards let go of an agent, which unfinished cards hold on to it, and the messages that refuse a change those cards forbid. <see cref="AgentService"/> and the settings import both write agents through it, so the two follow one set of rules.</summary>
internal static class AgentStore
{
	private const string RemovalNotConfirmedMessage = "Removing the challenger would end the challenge of cards that were not confirmed, so nothing was changed.";

	// Finished cards are the only cards that let go of an agent; every other card keeps the agents it was given.
	private static readonly CardLane[] s_finishedLanes = [.. CardLifecycleRules.FinishedLanes];

	/// <summary>Gives an agent the fields of an input.</summary>
	/// <param name="agent">The agent, new or tracked.</param>
	/// <param name="input">The input, normalized by <see cref="AgentInputRules.Normalize"/>.</param>
	public static void Apply(Agent agent, AgentInput input)
	{
		agent.Name = input.Name;
		agent.Harness = input.Harness;
		agent.Authentication = input.Authentication;
		agent.Command = input.Command;
		agent.Arguments = input.Arguments;
		agent.CanWork = input.CanWork;
		agent.CanReview = input.CanReview;
		agent.CanMerge = input.CanMerge;
		agent.CanChallenge = input.CanChallenge;
	}

	/// <summary>Removes an agent from the given roles on every finished card (complete or closed), then counts the unfinished cards that still have it in those roles. An unfinished card keeps its agents: every card needs its worker until it is merged, and clearing a reviewer would silently skip its review. Rounds already run keep their own copy of the agent. The release is the transaction's first write, so it takes the database's write lock (on SQL Server, the locks of the rows it changes) before the count, and a pipeline write racing it fails its version check and re-reads. The caller rolls back when any count is not zero.</summary>
	/// <param name="context">The context, inside the caller's transaction.</param>
	/// <param name="agentId">The agent.</param>
	/// <param name="releaseWorker">Whether the worker role is released.</param>
	/// <param name="releaseReviewer">Whether the reviewer role is released.</param>
	/// <param name="now">The time the released cards are stamped with.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The unfinished cards that keep the agent as worker, as reviewer, and in either role (a card holding it in both roles counts once).</returns>
	public static async Task<(int Working, int Reviewing, int Cards)> ReleaseAsync(ProjectDbContext context, int agentId, bool releaseWorker, bool releaseReviewer, DateTime now, CancellationToken cancellationToken)
	{
		CardLane[] finishedLanes = s_finishedLanes;

		// One statement clears both roles, so a card advances its version once even when the agent held both.
		await context.Cards.Where(card => finishedLanes.Contains(card.Lane) && ((releaseWorker && card.WorkerAgentId == agentId) || (releaseReviewer && card.ReviewerAgentId == agentId))).ExecuteUpdateAsync(changes => changes.SetProperty(card => card.WorkerAgentId, card => releaseWorker && card.WorkerAgentId == agentId ? null : card.WorkerAgentId).SetProperty(card => card.ReviewerAgentId, card => releaseReviewer && card.ReviewerAgentId == agentId ? null : card.ReviewerAgentId).SetProperty(card => card.Version, card => card.Version + 1).SetProperty(card => card.UpdatedUtc, now), cancellationToken);

		return await CountUnfinishedAsync(context, agentId, releaseWorker, releaseReviewer, cancellationToken);
	}

	/// <summary>Counts the unfinished cards that have an agent in the given roles, without changing anything.</summary>
	/// <param name="context">The context.</param>
	/// <param name="agentId">The agent.</param>
	/// <param name="worker">Whether the worker role is counted.</param>
	/// <param name="reviewer">Whether the reviewer role is counted.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The unfinished cards that have the agent as worker, as reviewer, and in either role (a card holding it in both roles counts once).</returns>
	public static async Task<(int Working, int Reviewing, int Cards)> CountUnfinishedAsync(ProjectDbContext context, int agentId, bool worker, bool reviewer, CancellationToken cancellationToken)
	{
		CardLane[] finishedLanes = s_finishedLanes;

		int working = worker ? await context.Cards.CountAsync(card => card.WorkerAgentId == agentId && !finishedLanes.Contains(card.Lane), cancellationToken) : 0;
		int reviewing = reviewer ? await context.Cards.CountAsync(card => card.ReviewerAgentId == agentId && !finishedLanes.Contains(card.Lane), cancellationToken) : 0;
		int cards = await context.Cards.CountAsync(card => !finishedLanes.Contains(card.Lane) && ((worker && card.WorkerAgentId == agentId) || (reviewer && card.ReviewerAgentId == agentId)), cancellationToken);

		return (working, reviewing, cards);
	}

	/// <summary>Clears the merge role from every agent but one, as one statement. Run before any tracked write that gives an agent the role, so the unique index on the role never sees two merge agents, whatever order the writes are sent in.</summary>
	/// <param name="context">The context, inside the caller's transaction.</param>
	/// <param name="keptAgentId">The agent that keeps the role if it has it, or <see langword="null"/> to clear it from every agent.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task that completes when the role is cleared.</returns>
	public static Task<int> ClearMergeRoleExceptAsync(ProjectDbContext context, int? keptAgentId, CancellationToken cancellationToken)
	{
		return context.Agents.Where(agent => agent.CanMerge && agent.Id != keptAgentId).ExecuteUpdateAsync(changes => changes.SetProperty(agent => agent.CanMerge, false), cancellationToken);
	}

	/// <summary>Clears the challenger role from every agent but one, as one statement, for the same reason as <see cref="ClearMergeRoleExceptAsync"/>.</summary>
	/// <param name="context">The context, inside the caller's transaction.</param>
	/// <param name="keptAgentId">The agent that keeps the role if it has it, or <see langword="null"/> to clear it from every agent.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task that completes when the role is cleared.</returns>
	public static Task<int> ClearChallengerRoleExceptAsync(ProjectDbContext context, int? keptAgentId, CancellationToken cancellationToken)
	{
		return context.Agents.Where(agent => agent.CanChallenge && agent.Id != keptAgentId).ExecuteUpdateAsync(changes => changes.SetProperty(agent => agent.CanChallenge, false), cancellationToken);
	}

	/// <summary>Clears the challenger role from one agent, as one statement.</summary>
	/// <param name="context">The context, inside the caller's transaction.</param>
	/// <param name="agentId">The agent.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns><see langword="true"/> when the agent had the role.</returns>
	public static async Task<bool> ClearChallengerRoleAsync(ProjectDbContext context, int agentId, CancellationToken cancellationToken)
	{
		return await context.Agents.Where(agent => agent.Id == agentId && agent.CanChallenge).ExecuteUpdateAsync(changes => changes.SetProperty(agent => agent.CanChallenge, false), cancellationToken) > 0;
	}

	/// <summary>Lets the unfinished cards go of a challenger the project is about to lose without getting another: those that leave the challenge to the challenger's choice are no longer challenged. Finished cards keep what they were set to. Then counts the unfinished cards that must be challenged, which hold on to it; the count follows the write, so a card another caller saved meanwhile is counted. The caller refuses the change and rolls back when any card holds on.</summary>
	/// <param name="context">The context, inside the caller's transaction.</param>
	/// <param name="now">The time the changed cards are stamped with.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The number of unfinished cards that are always challenged.</returns>
	public static async Task<int> ReleaseChallengesAsync(ProjectDbContext context, DateTime now, CancellationToken cancellationToken)
	{
		CardLane[] finishedLanes = s_finishedLanes;

		await context.Cards.Where(card => card.Challenge == CardChallenge.ChallengersChoice && !finishedLanes.Contains(card.Lane)).ExecuteUpdateAsync(changes => changes.SetProperty(card => card.Challenge, CardChallenge.Never).SetProperty(card => card.Version, card => card.Version + 1).SetProperty(card => card.UpdatedUtc, now), cancellationToken);

		return await CountAlwaysChallengedAsync(context, cancellationToken);
	}

	/// <summary>Counts the unfinished cards that are always challenged, without changing anything.</summary>
	/// <param name="context">The context.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The number of cards.</returns>
	public static Task<int> CountAlwaysChallengedAsync(ProjectDbContext context, CancellationToken cancellationToken)
	{
		CardLane[] finishedLanes = s_finishedLanes;

		return context.Cards.CountAsync(card => card.Challenge == CardChallenge.Always && !finishedLanes.Contains(card.Lane), cancellationToken);
	}

	/// <summary>Takes the role from a challenger the project gets no successor for, under the one rule for it: refused while an unfinished card must always be challenged, and refused when the cards that would change are not the ones the caller consented to. Clearing the role is the first write, which takes the database's write lock, so the cards that are compared are the cards that change. The caller rolls back a refusal.</summary>
	/// <param name="context">The context, inside the caller's transaction.</param>
	/// <param name="challenger">The project's challenger.</param>
	/// <param name="consent">What the caller knows about the cards that would change.</param>
	/// <param name="now">The time the changed cards are stamped with.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>Success once the role is gone and the cards are changed, or the refusal.</returns>
	public static async Task<ServiceResult> LoseChallengerAsync(ProjectDbContext context, Agent challenger, ChallengerRemovalConsent consent, DateTime now, CancellationToken cancellationToken)
	{
		await ClearChallengerRoleExceptAsync(context, null, cancellationToken);

		int challenged = await CountAlwaysChallengedAsync(context, cancellationToken);
		if (challenged > 0)
		{
			return ServiceResult.Failure(KeepChallengerRefusal(challenger.Name, challenged));
		}

		if (!consent.Covers(await ReadChallengerRemovalAsync(context, challenger.Id, challenger, cancellationToken)))
		{
			return ServiceResult.Failure(RemovalNotConfirmedMessage, ServiceRefusal.ChallengerRemovalNotConfirmed);
		}

		await ReleaseChallengesAsync(context, now, cancellationToken);

		return ServiceResult.Success();
	}

	/// <summary>Says what taking the challenger role from an agent, with no other getting it, does to the unfinished cards that leave the challenge to its choice (see <see cref="ReleaseChallengesAsync"/>), without changing anything, so a person can be asked first. An agent that is not the challenger has nothing to lose, and the revision is then one that no removal has.</summary>
	/// <param name="context">The context.</param>
	/// <param name="agentId">The agent that would lose the role.</param>
	/// <param name="challenger">The project's challenger, or <see langword="null"/> when it has none.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>Who the challenger is, and the cards that would change.</returns>
	public static async Task<ChallengerRemoval> ReadChallengerRemovalAsync(ProjectDbContext context, int agentId, Agent? challenger, CancellationToken cancellationToken)
	{
		if (challenger?.Id != agentId)
		{
			return new ChallengerRemoval(agentId, challenger?.Id, challenger?.Name, 0, SettingsRevision.Hash(new { NotTheChallenger = agentId, ChallengerId = challenger?.Id }));
		}

		CardLane[] finishedLanes = s_finishedLanes;
		List<int> cards = await context.Cards.Where(card => card.Challenge == CardChallenge.ChallengersChoice && !finishedLanes.Contains(card.Lane)).Select(card => card.Id).OrderBy(id => id).ToListAsync(cancellationToken);

		return new ChallengerRemoval(agentId, challenger.Id, challenger.Name, cards.Count, SettingsRevision.Hash(new { ChallengerId = challenger.Id, Cards = cards }));
	}

	/// <summary>Gets the message that refuses taking the challenger role from an agent the person did not mean, because it got the role since.</summary>
	/// <param name="name">The name of the agent that is the challenger now.</param>
	/// <returns>The message.</returns>
	public static string OtherChallengerRefusal(string name)
	{
		return $"Agent '{name}' is the challenger now, so nothing was changed.";
	}

	/// <summary>Gets the message that refuses leaving the project without a challenger while unfinished cards must be challenged.</summary>
	/// <param name="name">The challenger's name.</param>
	/// <param name="cards">The unfinished cards that are always challenged.</param>
	/// <returns>The message.</returns>
	public static string KeepChallengerRefusal(string name, int cards)
	{
		return $"Agent '{name}' is the challenger, and {UnfinishedCards(cards)} must always be challenged. Choose another challenger first, or change those cards.";
	}

	/// <summary>Gets the message that refuses taking the worker role from an agent that unfinished cards have as their worker.</summary>
	/// <param name="name">The agent's name.</param>
	/// <param name="working">The unfinished cards that have it as worker.</param>
	/// <returns>The message.</returns>
	public static string KeepWorkerRefusal(string name, int working)
	{
		return $"Agent '{name}' is the worker of {UnfinishedCards(working)} and must keep the worker role.";
	}

	/// <summary>Gets the message that refuses taking the reviewer role from an agent that unfinished cards have as their reviewer.</summary>
	/// <param name="name">The agent's name.</param>
	/// <param name="reviewing">The unfinished cards that have it as reviewer.</param>
	/// <returns>The message.</returns>
	public static string KeepReviewerRefusal(string name, int reviewing)
	{
		return $"Agent '{name}' is the reviewer of {UnfinishedCards(reviewing)} and must keep the reviewer role.";
	}

	/// <summary>Gets the message that refuses deleting an agent that unfinished cards use.</summary>
	/// <param name="name">The agent's name.</param>
	/// <param name="working">The unfinished cards that have it as worker.</param>
	/// <param name="reviewing">The unfinished cards that have it as reviewer.</param>
	/// <param name="cards">The unfinished cards that have it in either role.</param>
	/// <returns>The message.</returns>
	public static string DeleteRefusal(string name, int working, int reviewing, int cards)
	{
		List<string> parts = [];
		if (working > 0)
		{
			parts.Add($"{working} as worker");
		}

		if (reviewing > 0)
		{
			parts.Add($"{reviewing} as reviewer");
		}

		return $"Agent '{name}' is assigned to {UnfinishedCards(cards)} ({string.Join(", ", parts)}) and cannot be deleted.";
	}

	/// <summary>Gets the words for a number of unfinished cards.</summary>
	/// <param name="count">The number of cards, at least one.</param>
	/// <returns>The words, which start a sentence or continue one.</returns>
	public static string UnfinishedCards(int count)
	{
		return count == 1 ? "1 card that is not complete" : $"{count} cards that are not complete";
	}
}
