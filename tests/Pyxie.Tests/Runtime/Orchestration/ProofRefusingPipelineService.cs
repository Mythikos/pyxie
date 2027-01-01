using Pyxie.Data.Enums;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Data.Services.Results;

namespace Pyxie.Tests.Runtime.Orchestration;

/// <summary>A pipeline service that refuses every result with a proof and passes everything else on, so a test can see what the orchestrator does with a proven finding it cannot record.</summary>
public sealed class ProofRefusingPipelineService : ICardPipelineService
{
	/// <summary>What the refusal says.</summary>
	public const string Refusal = "Refused by the test.";

	private readonly ICardPipelineService _pipeline;

	/// <summary>Initializes a new instance of the <see cref="ProofRefusingPipelineService"/> class.</summary>
	/// <param name="pipeline">The service everything else goes to.</param>
	public ProofRefusingPipelineService(ICardPipelineService pipeline)
	{
		_pipeline = pipeline;
	}

	/// <inheritdoc/>
	public Task<int> RecoverInterruptedAsync(CancellationToken cancellationToken)
	{
		return _pipeline.RecoverInterruptedAsync(cancellationToken);
	}

	/// <inheritdoc/>
	public Task<PipelineWork?> ClaimNextAsync(CancellationToken cancellationToken)
	{
		return _pipeline.ClaimNextAsync(cancellationToken);
	}

	/// <inheritdoc/>
	public Task<ServiceResult<PipelineWork?>> RecordResultAsync(int roundId, RoundResult result, RoundReport report, CancellationToken cancellationToken)
	{
		return report.Proof is null ? _pipeline.RecordResultAsync(roundId, result, report, cancellationToken) : Task.FromResult(ServiceResult<PipelineWork?>.Failure(Refusal));
	}

	/// <inheritdoc/>
	public Task<ServiceResult> InterruptAsync(int roundId, string note, CancellationToken cancellationToken)
	{
		return _pipeline.InterruptAsync(roundId, note, cancellationToken);
	}

	/// <inheritdoc/>
	public Task<ServiceResult> InterruptAsync(int roundId, RoundReport report, CancellationToken cancellationToken)
	{
		return _pipeline.InterruptAsync(roundId, report, cancellationToken);
	}
}
