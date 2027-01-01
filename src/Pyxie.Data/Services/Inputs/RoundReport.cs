using Pyxie.Data.Entities;

namespace Pyxie.Data.Services.Inputs;

/// <summary>What the pipeline records when a round finishes.</summary>
/// <param name="Note">The short reason shown in history, at most <see cref="Limits.PyxieLimits.MaxRoundNoteLength"/> characters. Required for the outcomes <see cref="Rules.PipelineRules.RequiresNote"/> names.</param>
/// <param name="Report">What the round produced, at most <see cref="Limits.PyxieLimits.MaxRoundReportLength"/> characters: the worker's handoff summary, the gate output, the reviewer's findings, the challenger's finding, the reviewer's ruling on it, or the merge agent's handoff on its resolution. Later briefings quote it, so the next agent sees the exact output.</param>
public sealed record RoundReport(string? Note, string? Report)
{
	/// <summary>Gets the proof of a challenger's finding, at most <see cref="Limits.PyxieLimits.MaxRoundProofLength"/> characters. Only a challenge round reported as failed may have one; without it the finding is recorded as unproven.</summary>
	public string? Proof { get; init; }

	/// <summary>Gets durable media to associate with the round in its finalization transaction.</summary>
	public IReadOnlyList<MediaFile> Media { get; init; } = [];
}
