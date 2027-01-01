using System.Text.RegularExpressions;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Limits;
using Pyxie.Data.Services.Inputs;
using Pyxie.Runtime.Orchestration;

using Xunit;

namespace Pyxie.Tests.Runtime.Orchestration;

/// <summary>What a verdict records when a round ends: the note fits one line's worth, the report keeps its head and tail, and rounds that need a reason always have one.</summary>
public sealed class RoundVerdictTests
{
	private const int ReportHeadLength = 20_000;

	[Theory]
	[InlineData(nameof(RoundVerdict.Failed), RoundResult.Failed)]
	[InlineData(nameof(RoundVerdict.Outdated), RoundResult.Outdated)]
	[InlineData(nameof(RoundVerdict.Errored), RoundResult.Errored)]
	[InlineData(nameof(RoundVerdict.Blocked), RoundResult.Blocked)]
	public void Factory_KeepsTheResultNoteAndReport(string factory, RoundResult expected)
	{
		RoundVerdict verdict = factory switch
		{
			nameof(RoundVerdict.Failed) => RoundVerdict.Failed("why", "details"),
			nameof(RoundVerdict.Outdated) => RoundVerdict.Outdated("why", "details"),
			nameof(RoundVerdict.Errored) => RoundVerdict.Errored("why", "details"),
			_ => RoundVerdict.Blocked("why", "details"),
		};

		Assert.Equal(new RoundVerdict(expected, "why", "details"), verdict);
	}

	[Fact]
	public void Succeeded_HasNoReportUnlessGivenOne()
	{
		Assert.Equal(new RoundVerdict(RoundResult.Succeeded, "done", null), RoundVerdict.Succeeded("done"));
		Assert.Equal(new RoundVerdict(RoundResult.Succeeded, null, "details"), RoundVerdict.Succeeded(null, "details"));
	}

	[Fact]
	public void ToRoundReport_ClipsANoteLongerThanTheLimitToExactlyTheLimitEndingInAnEllipsis()
	{
		RoundVerdict verdict = RoundVerdict.Failed(new string('n', PyxieLimits.MaxRoundNoteLength + 500));

		RoundReport report = verdict.ToRoundReport(RoundKind.Review);

		Assert.NotNull(report.Note);
		Assert.Equal(PyxieLimits.MaxRoundNoteLength, report.Note.Length);
		Assert.Equal(new string('n', PyxieLimits.MaxRoundNoteLength - 1) + "…", report.Note);
	}

	[Fact]
	public void ToRoundReport_KeepsANoteThatIsExactlyTheLimit()
	{
		string note = new('n', PyxieLimits.MaxRoundNoteLength);

		RoundReport report = RoundVerdict.Failed(note).ToRoundReport(RoundKind.Review);

		Assert.Equal(note, report.Note);
	}

	[Fact]
	public void ToRoundReport_TrimsTheNote()
	{
		RoundReport report = RoundVerdict.Failed("  needs a test \r\n").ToRoundReport(RoundKind.Review);

		Assert.Equal("needs a test", report.Note);
	}

	[Fact]
	public void ToRoundReport_KeepsAReportThatFitsTheLimitExactlyAsItIs()
	{
		string report = "  details\n" + new string('r', PyxieLimits.MaxRoundReportLength - "  details\n".Length);

		RoundReport recorded = RoundVerdict.Succeeded("done", report).ToRoundReport(RoundKind.Work);

		Assert.Equal(PyxieLimits.MaxRoundReportLength, report.Length);
		Assert.Equal(report, recorded.Report);
	}

	[Fact]
	public void ToRoundReport_ShortensALongReportToItsHeadAndItsTailWithAMarkerForTheMiddle()
	{
		// The middle holds the only 'M' characters, so none of them may survive while the head and the tail do.
		string head = new('A', ReportHeadLength);
		string middle = new('M', 100_000);
		string tail = new('Z', 100_000);
		string original = head + middle + tail;

		RoundReport recorded = RoundVerdict.Succeeded("done", original).ToRoundReport(RoundKind.Work);

		string text = recorded.Report ?? string.Empty;
		Assert.True(text.Length <= PyxieLimits.MaxRoundReportLength, $"The report is {text.Length} characters; the limit is {PyxieLimits.MaxRoundReportLength}.");
		Assert.StartsWith(head, text, StringComparison.Ordinal);
		Assert.EndsWith(new string('Z', 1000), text, StringComparison.Ordinal);
		Assert.DoesNotContain('M', text);
		Match marker = Regex.Match(text, @"\[truncated: (\d+) characters omitted\]");
		Assert.True(marker.Success, "A shortened report says that the middle was cut.");
		int keptTail = text.Length - text.LastIndexOf('\n') - 1;
		Assert.Equal(original.Length, ReportHeadLength + int.Parse(marker.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) + keptTail);
	}

	[Fact]
	public void ToRoundReport_KeepsTheProofApartAndShortensItOnItsOwn()
	{
		RoundVerdict verdict = RoundVerdict.Failed("why", "details") with { Proof = "PROOFSTART" + new string('p', 200_000) + "PROOFEND" };

		RoundReport report = verdict.ToRoundReport(RoundKind.Challenge);

		Assert.Equal("details", report.Report);
		Assert.NotNull(report.Proof);
		Assert.InRange(report.Proof.Length, PyxieLimits.MaxRoundProofLength - 100, PyxieLimits.MaxRoundProofLength);
		Assert.StartsWith("PROOFSTART", report.Proof, StringComparison.Ordinal);
		Assert.EndsWith("PROOFEND", report.Proof, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(200_000)]
	public void ToBlocked_MovesTheProofIntoTheReportWithTheStartAndTheEndOfBoth(int filler)
	{
		MediaFile file = new() { Name = "repro.sh" };
		RoundVerdict verdict = RoundVerdict.Failed("finding", "FINDSTART" + new string('f', filler) + "FINDEND") with { Proof = "PROOFSTART" + new string('p', filler) + "PROOFEND", Media = [file] };

		RoundVerdict blocked = verdict.ToBlocked("could not record");
		RoundReport report = blocked.ToRoundReport(RoundKind.Challenge);

		Assert.Equal((RoundResult.Blocked, "could not record", null), (blocked.Result, report.Note, report.Proof));
		Assert.Equal(blocked.Report, report.Report);
		Assert.All(["FINDSTART", "FINDEND\n\nThe proof of the finding:\n\nPROOFSTART", "PROOFEND"], text => Assert.Contains(text, report.Report, StringComparison.Ordinal));
		Assert.Same(file, Assert.Single(report.Media));
	}

	[Fact]
	public void ToBlocked_StartsTheReportWithTheNoteOfTheVerdictItReplaces()
	{
		Assert.Equal(RoundVerdict.Blocked("why", "finding\n\ndetails\n\nThe proof of the finding:\n\n\tproof\n"), (RoundVerdict.Failed("finding", "details") with { Proof = "\tproof\n" }).ToBlocked("why"));
		Assert.Equal(RoundVerdict.Blocked("why", "finding\n\nThe proof of the finding:\n\nproof"), (RoundVerdict.Failed("finding") with { Proof = "proof" }).ToBlocked("why"));
		Assert.Equal(RoundVerdict.Blocked("why", "needs a test"), RoundVerdict.Failed("needs a test").ToBlocked("why"));
		Assert.Equal(RoundVerdict.Blocked("why", "done\n\ndetails"), RoundVerdict.Succeeded(" done ", "details").ToBlocked("why"));
	}

	[Theory]
	[InlineData(null, "details", "details")]
	[InlineData(" \n", "details", "details")]
	[InlineData("It breaks", "It breaks on empty names.", "It breaks on empty names.")]
	[InlineData("It breaks", "  It breaks on empty names.", "  It breaks on empty names.")]
	[InlineData("It breaks", " \n", "It breaks")]
	[InlineData(null, null, null)]
	public void ToBlocked_LeavesOutABlankNoteAndOneTheReportStartsWith(string? note, string? report, string? expected)
	{
		Assert.Equal(RoundVerdict.Blocked("why", expected), new RoundVerdict(RoundResult.Failed, note, report).ToBlocked("why"));
	}

	[Fact]
	public void ToBlocked_ShortensAVeryLongNoteTogetherWithTheReportSoALongProofKeepsItsStartAndEnd()
	{
		RoundVerdict verdict = RoundVerdict.Failed("NOTESTART" + new string('n', 200_000), "details REPORTEND") with { Proof = "PROOFSTART" + new string('p', 200_000) + "PROOFEND" };

		RoundVerdict blocked = verdict.ToBlocked("why");

		Assert.NotNull(blocked.Report);
		Assert.InRange(blocked.Report.Length, PyxieLimits.MaxRoundReportLength - 200, PyxieLimits.MaxRoundReportLength);
		Assert.StartsWith("NOTESTART", blocked.Report, StringComparison.Ordinal);
		Assert.Contains("REPORTEND\n\nThe proof of the finding:\n\nPROOFSTART", blocked.Report, StringComparison.Ordinal);
		Assert.EndsWith("PROOFEND", blocked.Report, StringComparison.Ordinal);
		Assert.Equal(blocked.Report, blocked.ToRoundReport(RoundKind.Challenge).Report);
	}

	[Fact]
	public void ToBlocked_OfAVeryLongNoteWithoutAProof_IsShortenedWhenItIsRecorded()
	{
		RoundReport report = RoundVerdict.Failed("NOTESTART" + new string('n', 200_000) + "NOTEEND").ToBlocked("why").ToRoundReport(RoundKind.Review);

		Assert.NotNull(report.Report);
		Assert.InRange(report.Report.Length, PyxieLimits.MaxRoundReportLength - 100, PyxieLimits.MaxRoundReportLength);
		Assert.StartsWith("NOTESTART", report.Report, StringComparison.Ordinal);
		Assert.EndsWith("NOTEEND", report.Report, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("  \r\n\t ")]
	public void ToRoundReport_RecordsNoReportForABlankOne(string? report)
	{
		RoundReport recorded = RoundVerdict.Succeeded("done", report).ToRoundReport(RoundKind.Work);

		Assert.Null(recorded.Report);
	}

	[Theory]
	[InlineData(RoundResult.Failed, "The round failed without saying why.")]
	[InlineData(RoundResult.Errored, "The round broke without saying why.")]
	[InlineData(RoundResult.Blocked, "The round needs a person without saying why.")]
	public void ToRoundReport_GivesRoundsThatNeedAReasonADefaultNoteWhenTheyHaveNone(RoundResult result, string expected)
	{
		Assert.Equal(expected, new RoundVerdict(result, null, null).ToRoundReport(RoundKind.Review).Note);
		Assert.Equal(expected, new RoundVerdict(result, string.Empty, null).ToRoundReport(RoundKind.Review).Note);
		Assert.Equal(expected, new RoundVerdict(result, "  \t\r\n", null).ToRoundReport(RoundKind.Review).Note);
	}

	[Theory]
	[InlineData(RoundKind.Challenge, RoundResult.Failed, "The challenger reported a finding with proof, without saying what it is.")]
	[InlineData(RoundKind.Challenge, RoundResult.Unproven, "The challenger reported a finding without saying what it is, and gave no proof.")]
	[InlineData(RoundKind.Challenge, RoundResult.Declined, "The challenger declined without saying why.")]
	[InlineData(RoundKind.Challenge, RoundResult.Errored, "The round broke without saying why.")]
	[InlineData(RoundKind.ProofCheck, RoundResult.Failed, "The reviewer found the proof valid without saying why.")]
	[InlineData(RoundKind.ProofCheck, RoundResult.Succeeded, "The reviewer found the proof invalid without saying why.")]
	[InlineData(RoundKind.ProofCheck, RoundResult.Blocked, "The round needs a person without saying why.")]
	public void ToRoundReport_GivesEveryChallengeOutcomeThatMustBeExplainedADefaultNote(RoundKind kind, RoundResult result, string expected)
	{
		Assert.Equal(expected, new RoundVerdict(result, " ", null).ToRoundReport(kind).Note);
	}

	[Fact]
	public void ToRoundReport_OfAChallengeThatFoundNothing_NeedsNoNote()
	{
		Assert.Null(new RoundVerdict(RoundResult.Succeeded, null, null).ToRoundReport(RoundKind.Challenge).Note);
	}

	[Theory]
	[InlineData(RoundResult.Failed)]
	[InlineData(RoundResult.Errored)]
	[InlineData(RoundResult.Blocked)]
	public void ToRoundReport_KeepsTheNoteOfARoundThatNeedsOne(RoundResult result)
	{
		RoundReport recorded = new RoundVerdict(result, "the real reason", "details").ToRoundReport(RoundKind.Review);

		Assert.Equal(new RoundReport("the real reason", "details"), recorded);
	}

	[Theory]
	[InlineData(RoundResult.Succeeded)]
	[InlineData(RoundResult.Outdated)]
	public void ToRoundReport_RecordsNoNoteForRoundsThatNeedNoneWhenTheyHaveNone(RoundResult result)
	{
		Assert.Null(new RoundVerdict(result, null, null).ToRoundReport(RoundKind.Merge).Note);
		Assert.Null(new RoundVerdict(result, "   ", null).ToRoundReport(RoundKind.Merge).Note);
	}

	[Theory]
	[InlineData(RoundResult.Succeeded)]
	[InlineData(RoundResult.Outdated)]
	public void ToRoundReport_KeepsTheNoteOfARoundThatNeedsNone(RoundResult result)
	{
		Assert.Equal("a note", new RoundVerdict(result, "a note", null).ToRoundReport(RoundKind.Merge).Note);
	}
}
