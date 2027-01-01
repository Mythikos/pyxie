using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Limits;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Data.Services.Rules;
using Pyxie.Runtime.Media;

namespace Pyxie.Runtime.Orchestration;

/// <summary>What running a round came to: the result to report and what to record with it.</summary>
/// <param name="Result">The result.</param>
/// <param name="Note">The short reason for history.</param>
/// <param name="Report">The details: the agent's report, gate output, or merge result.</param>
public sealed record RoundVerdict(RoundResult Result, string? Note, string? Report)
{
	// Keeps the start of long output, where the command line and first errors are, and more of its end, where summaries are.
	private const int ReportHeadLength = 20_000;

	private const string ProofLabel = "The proof of the finding:";

	/// <summary>Gets the proof of a challenger's finding; no other verdict has one.</summary>
	public string? Proof { get; init; }

	/// <summary>Gets the durable output files finalized with this verdict.</summary>
	public IReadOnlyList<MediaFile> Media { get; init; } = [];

	/// <summary>Creates a verdict for a round that went well.</summary>
	/// <param name="note">The note, if any.</param>
	/// <param name="report">The report, if any.</param>
	/// <returns>The verdict.</returns>
	public static RoundVerdict Succeeded(string? note, string? report = null)
	{
		return new RoundVerdict(RoundResult.Succeeded, note, report);
	}

	/// <summary>Creates a verdict for a failed gate, a rejection, or a merge conflict.</summary>
	/// <param name="note">Why.</param>
	/// <param name="report">The details.</param>
	/// <returns>The verdict.</returns>
	public static RoundVerdict Failed(string note, string? report = null)
	{
		return new RoundVerdict(RoundResult.Failed, note, report);
	}

	/// <summary>Creates a verdict for a merge whose target branch had moved on.</summary>
	/// <param name="note">What happened.</param>
	/// <param name="report">The details.</param>
	/// <returns>The verdict.</returns>
	public static RoundVerdict Outdated(string note, string? report = null)
	{
		return new RoundVerdict(RoundResult.Outdated, note, report);
	}

	/// <summary>Creates a verdict for a round that broke but may succeed on another attempt.</summary>
	/// <param name="note">What broke.</param>
	/// <param name="report">The details.</param>
	/// <returns>The verdict.</returns>
	public static RoundVerdict Errored(string note, string? report = null)
	{
		return new RoundVerdict(RoundResult.Errored, note, report);
	}

	/// <summary>Creates a verdict for a round that cannot go on until a person fixes something.</summary>
	/// <param name="note">What needs fixing.</param>
	/// <param name="report">The details.</param>
	/// <returns>The verdict.</returns>
	public static RoundVerdict Blocked(string note, string? report = null)
	{
		return new RoundVerdict(RoundResult.Blocked, note, report);
	}

	/// <summary>Adds what came of the round's media: its files, and the problems in a section that ends the report, so what the report already says stays first.</summary>
	/// <param name="media">The round's media.</param>
	/// <returns>The verdict.</returns>
	public RoundVerdict WithMedia(MediaCollection media)
	{
		if (media.Problems.Count == 0)
		{
			return this with { Media = media.Files };
		}

		string separator = string.IsNullOrEmpty(Report) ? string.Empty : "\n\n";

		return this with { Media = media.Files, Report = $"{Report}{separator}Media:\n{string.Join('\n', media.Problems)}" };
	}

	/// <summary>Creates the blocked verdict that takes this one's place when it could not be recorded. What the round produced is kept: its files, and in the report its note, its report, and the proof of a finding, because the note now says why the verdict could not be recorded and a blocked round has no proof of its own.</summary>
	/// <param name="note">Why the verdict could not be recorded.</param>
	/// <returns>The verdict.</returns>
	public RoundVerdict ToBlocked(string note)
	{
		string? report = NoteAndReport();
		if (!string.IsNullOrWhiteSpace(Proof))
		{
			string separator = report is null ? string.Empty : "\n\n";
			string label = $"{separator}{ProofLabel}\n\n";
			(string finding, string proof) = ReportText.ExcerptProven(report ?? string.Empty, Proof, PyxieLimits.MaxRoundReportLength - label.Length);
			report = finding + label + proof;
		}

		return Blocked(note, report) with { Media = Media };
	}

	/// <summary>Gets what to record, fitted to the limits the pipeline enforces: the note is shortened to one line's worth, an outcome that must say why gets a default note when it has none, and the report and the proof each keep their beginning and end.</summary>
	/// <param name="kind">The kind of round the verdict is for, which decides what its result means.</param>
	/// <returns>The report for <see cref="ICardPipelineService.RecordResultAsync"/>.</returns>
	public RoundReport ToRoundReport(RoundKind kind)
	{
		string? note = string.IsNullOrWhiteSpace(Note) ? null : ReportText.Clip(Note.Trim(), PyxieLimits.MaxRoundNoteLength);
		if (note is null && PipelineRules.OutcomeOf(kind, Result) is RoundOutcome outcome && PipelineRules.RequiresNote(outcome))
		{
			note = DefaultNote(outcome);
		}

		string? report = string.IsNullOrWhiteSpace(Report) ? null : ReportText.Excerpt(Report, PyxieLimits.MaxRoundReportLength, ReportHeadLength);

		string? proof = string.IsNullOrWhiteSpace(Proof) ? null : ReportText.Excerpt(Proof, PyxieLimits.MaxRoundProofLength, ReportHeadLength);

		return new RoundReport(note, report) { Proof = proof, Media = Media };
	}

	// Agents often open their report with the note, which then need not be said twice.
	private string? NoteAndReport()
	{
		string? note = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim();
		if (string.IsNullOrWhiteSpace(Report))
		{
			return note;
		}

		return note is null || Report.TrimStart().StartsWith(note, StringComparison.Ordinal) ? Report : $"{note}\n\n{Report}";
	}

	private static string DefaultNote(RoundOutcome outcome)
	{
		return outcome switch
		{
			RoundOutcome.Errored => "The round broke without saying why.",
			RoundOutcome.Blocked => "The round needs a person without saying why.",
			RoundOutcome.Declined => "The challenger declined without saying why.",
			RoundOutcome.Unproven => "The challenger reported a finding without saying what it is, and gave no proof.",
			RoundOutcome.Challenged => "The challenger reported a finding with proof, without saying what it is.",
			RoundOutcome.Upheld => "The reviewer found the proof valid without saying why.",
			RoundOutcome.Dismissed => "The reviewer found the proof invalid without saying why.",
			_ => "The round failed without saying why.",
		};
	}
}
