using Pyxie.Data.Entities;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.ReadModels;
using Pyxie.Data.Services.Results;

namespace Pyxie.Tests.Web.Rendering;

/// <summary>An agent service that does what the real one does, but counts its writes and lets a test change the project just before every write and every preview, as another tab can.</summary>
internal sealed class RacingAgentService : IAgentService
{
	private readonly IAgentService _inner;

	/// <summary>Initializes a new instance of the <see cref="RacingAgentService"/> class.</summary>
	/// <param name="inner">The service that does the work.</param>
	public RacingAgentService(IAgentService inner)
	{
		_inner = inner;
	}

	/// <summary>Gets or sets what another tab does just before each write, or <see langword="null"/> for nothing.</summary>
	public Func<Task>? BeforeWrite { get; set; }

	/// <summary>Gets or sets what another tab does just before each preview, or <see langword="null"/> for nothing.</summary>
	public Func<Task>? BeforePreview { get; set; }

	/// <summary>Gets the number of writes that were asked for, refused ones included.</summary>
	public int Writes { get; private set; }

	/// <inheritdoc/>
	public Task<IReadOnlyList<Agent>> ListAsync(CancellationToken cancellationToken)
	{
		return _inner.ListAsync(cancellationToken);
	}

	/// <inheritdoc/>
	public async Task<ServiceResult<Agent>> CreateAsync(AgentInput input, CancellationToken cancellationToken)
	{
		await EnterWriteAsync();

		return await _inner.CreateAsync(input, cancellationToken);
	}

	/// <inheritdoc/>
	public Task<ServiceResult<Agent>> UpdateAsync(int id, AgentInput input, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken) => UpdateIfCurrentAsync(id, input, null, challengerRemoval, cancellationToken);

	/// <inheritdoc/>
	public async Task<ServiceResult<Agent>> UpdateIfCurrentAsync(int id, AgentInput input, string? expectedRevision, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken)
	{
		await EnterWriteAsync();

		return await _inner.UpdateIfCurrentAsync(id, input, expectedRevision, challengerRemoval, cancellationToken);
	}

	/// <inheritdoc/>
	public async Task<ServiceResult> SetMergeAgentAsync(int? agentId, CancellationToken cancellationToken)
	{
		await EnterWriteAsync();

		return await _inner.SetMergeAgentAsync(agentId, cancellationToken);
	}

	/// <inheritdoc/>
	public async Task<ServiceResult> SetChallengerAsync(int? agentId, int? expectedChallengerId, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken)
	{
		await EnterWriteAsync();

		return await _inner.SetChallengerAsync(agentId, expectedChallengerId, challengerRemoval, cancellationToken);
	}

	/// <inheritdoc/>
	public async Task<ServiceResult<ChallengerRemoval>> PreviewClearingChallengerAsync(int agentId, CancellationToken cancellationToken)
	{
		if (BeforePreview is not null)
		{
			await BeforePreview();
		}

		return await _inner.PreviewClearingChallengerAsync(agentId, cancellationToken);
	}

	/// <inheritdoc/>
	public Task<ServiceResult> DeleteAsync(int id, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken) => DeleteIfCurrentAsync(id, null, challengerRemoval, cancellationToken);

	/// <inheritdoc/>
	public async Task<ServiceResult> DeleteIfCurrentAsync(int id, string? expectedRevision, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken)
	{
		await EnterWriteAsync();

		return await _inner.DeleteIfCurrentAsync(id, expectedRevision, challengerRemoval, cancellationToken);
	}

	private async Task EnterWriteAsync()
	{
		Writes++;
		if (BeforeWrite is not null)
		{
			await BeforeWrite();
		}
	}
}
