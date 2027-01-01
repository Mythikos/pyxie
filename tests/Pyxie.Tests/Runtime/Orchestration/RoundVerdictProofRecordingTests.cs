using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Runtime.Harnesses;
using Pyxie.Runtime.Orchestration;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Orchestration;

/// <summary>A challenger's proof goes from its result file into the card's history as written: in a diff, a Makefile, or a script, the space around it can be what the proof shows.</summary>
public sealed class RoundVerdictProofRecordingTests
{
	[Theory]
	[InlineData("\"\\tmake other\\n\"", "\tmake other\n")]
	[InlineData("""{ "input": true,  "expected": false }""", """{ "input": true,  "expected": false }""")]
	public async Task AProof_IsRecordedExactlyAsTheChallengerWroteIt(string json, string expected)
	{
		await using PipelineRig rig = new();
		await rig.AddChallengerAsync();
		WorkCard card = await rig.CreateCardAsync("Card");
		PipelineWork challenge = await rig.ClaimAtAsync(RoundKind.Challenge);

		(RoundVerdict? verdict, string? problem) = HarnessResultFile.Parse($$"""{"outcome": "challenged", "note": "It breaks", "proof": {{json}} }""", RoundKind.Challenge);
		Assert.Null(problem);
		Assert.NotNull(verdict);
		ResultAssert.SucceededWithOptionalValue(await rig.Pipeline.RecordResultAsync(challenge.RoundId, verdict.Result, verdict.ToRoundReport(RoundKind.Challenge), TestContext.Current.CancellationToken));

		CardRound round = Assert.Single(await TestData.ReadRoundsAsync(rig.Database, card.Id), round => round.Kind == RoundKind.Challenge);
		Assert.Equal((RoundOutcome.Challenged, expected), (round.Outcome, round.Proof));
	}
}
