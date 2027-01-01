using Pyxie.Data.Enums;
using Pyxie.Data.Limits;
using Pyxie.Data.Services.Pipeline;

using Xunit;

namespace Pyxie.Tests.Services.Pipeline;

/// <summary>The words a challenger and a proof check may report, and what a finding's proof does to its result.</summary>
public sealed class PipelineContractChallengeTests
{
	[Theory]
	[InlineData(RoundKind.Challenge, "held", RoundResult.Succeeded)]
	[InlineData(RoundKind.Challenge, "challenged", RoundResult.Failed)]
	[InlineData(RoundKind.Challenge, "declined", RoundResult.Declined)]
	[InlineData(RoundKind.Challenge, "errored", RoundResult.Errored)]
	[InlineData(RoundKind.Challenge, "blocked", RoundResult.Blocked)]
	[InlineData(RoundKind.Challenge, "approved", null)]
	[InlineData(RoundKind.ProofCheck, "upheld", RoundResult.Failed)]
	[InlineData(RoundKind.ProofCheck, "dismissed", RoundResult.Succeeded)]
	[InlineData(RoundKind.ProofCheck, "held", null)]
	[InlineData(RoundKind.Review, "declined", null)]
	public void ResultOf_ReadsTheWordsOfThatKindOnly(RoundKind kind, string word, RoundResult? expected)
	{
		Assert.Equal(expected, PipelineContract.ResultOf(kind, word));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData(" \n")]
	public void WithProof_OfAFindingWithoutProof_IsUnprovenAndKeepsTheReport(string? proof)
	{
		Assert.Equal((RoundResult.Unproven, "Why"), PipelineContract.WithProof(RoundKind.Challenge, RoundResult.Failed, "Why", proof));
	}

	[Fact]
	public void WithProof_OfAProvenFinding_EndsTheReportWithTheProof()
	{
		Assert.Equal((RoundResult.Failed, "Why\n\n## Proof\n\nRun it."), PipelineContract.WithProof(RoundKind.Challenge, RoundResult.Failed, "Why\n", " Run it. "));
		Assert.Equal((RoundResult.Failed, "## Proof\n\nRun it."), PipelineContract.WithProof(RoundKind.Challenge, RoundResult.Failed, null, "Run it."));
	}

	[Theory]
	[InlineData(RoundKind.Challenge, RoundResult.Succeeded)]
	[InlineData(RoundKind.Challenge, RoundResult.Declined)]
	[InlineData(RoundKind.ProofCheck, RoundResult.Failed)]
	[InlineData(RoundKind.Review, RoundResult.Failed)]
	public void WithProof_OfAnyOtherResult_ChangesNothing(RoundKind kind, RoundResult result)
	{
		Assert.Equal((result, "Report"), PipelineContract.WithProof(kind, result, "Report", null));
		Assert.Equal((result, "Report"), PipelineContract.WithProof(kind, result, "Report", "Proof"));
	}

	[Fact]
	public void WithProof_OfAVeryLongFinding_KeepsTheProofWithinTheLimitOfAReport()
	{
		(RoundResult _, string? report) = PipelineContract.WithProof(RoundKind.Challenge, RoundResult.Failed, new string('r', 200_000), "PROOFSTART" + new string('p', 200_000) + "PROOFEND");

		Assert.NotNull(report);
		Assert.True(report.Length <= PyxieLimits.MaxRoundReportLength, $"The report is {report.Length} characters long.");
		Assert.Contains("## Proof\n\nPROOFSTART", report, StringComparison.Ordinal);
		Assert.EndsWith("PROOFEND", report, StringComparison.Ordinal);
	}
}
