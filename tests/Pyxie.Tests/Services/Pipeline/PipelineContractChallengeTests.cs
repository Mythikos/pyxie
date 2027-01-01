using Pyxie.Data.Enums;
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
	public void WithProof_OfAFindingWithoutProof_IsUnproven(string? proof)
	{
		Assert.Equal((RoundResult.Unproven, null), PipelineContract.WithProof(RoundKind.Challenge, RoundResult.Failed, proof));
	}

	[Fact]
	public void WithProof_OfAProvenFinding_KeepsTheProofExactlyAsGiven()
	{
		Assert.Equal((RoundResult.Failed, "\tmake other\n"), PipelineContract.WithProof(RoundKind.Challenge, RoundResult.Failed, "\tmake other\n"));
	}

	[Theory]
	[InlineData(RoundKind.Challenge, RoundResult.Succeeded)]
	[InlineData(RoundKind.Challenge, RoundResult.Declined)]
	[InlineData(RoundKind.Challenge, RoundResult.Unproven)]
	[InlineData(RoundKind.ProofCheck, RoundResult.Failed)]
	[InlineData(RoundKind.Review, RoundResult.Failed)]
	public void WithProof_OfAnyOtherResult_KeepsTheResultAndHasNoProof(RoundKind kind, RoundResult result)
	{
		Assert.Equal((result, null), PipelineContract.WithProof(kind, result, null));
		Assert.Equal((result, null), PipelineContract.WithProof(kind, result, "Proof"));
	}
}
