using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Instructions;
using Pyxie.Data.Limits;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Services.Pipeline;

/// <summary>The challenger judges the work for itself: its briefing carries nothing a reviewer said, only whether its own earlier findings were upheld or dismissed. The proof check gets the finding, and the worker and the next reviewer get the finding with its ruling.</summary>
public sealed class CardBriefingBuilderChallengeRoundTests
{
	private static WorkCard Card(CardChallenge challenge = CardChallenge.ChallengersChoice)
	{
		WorkCard card = InMemoryCard.Create();
		card.Challenge = challenge;

		return card;
	}

	private static CardRound[] History()
	{
		return
		[
			TestRound.Create(1, RoundKind.Work, RoundOutcome.Completed, "Wanda", "FIRSTWORKNOTE", "FIRSTWORKREPORT"),
			TestRound.Create(2, RoundKind.Gate, RoundOutcome.Passed, note: "GATENOTE", report: "GATEREPORT"),
			TestRound.Create(3, RoundKind.Review, RoundOutcome.Rejected, "Rita", "SECRETREJECTION", "SECRETREJECTIONREPORT"),
			TestRound.Create(4, RoundKind.Work, RoundOutcome.Completed, "Wanda", "SECONDWORKNOTE", "SECONDWORKREPORT"),
			TestRound.Create(5, RoundKind.Review, RoundOutcome.Approved, "Rita", "SECRETAPPROVAL", "SECRETAPPROVALREPORT"),
			TestRound.Create(6, RoundKind.Challenge, RoundOutcome.Challenged, "Chuck", "UPHELDFINDING", "UPHELDPROOF"),
			TestRound.Create(7, RoundKind.ProofCheck, RoundOutcome.Upheld, "Rita", "SECRETRULING", "SECRETRULINGREPORT"),
			TestRound.Create(8, RoundKind.Work, RoundOutcome.Completed, "Wanda", "THIRDWORKNOTE", "THIRDWORKREPORT"),
			TestRound.Create(9, RoundKind.Gate, RoundOutcome.Passed, report: "LASTGATEREPORT"),
			TestRound.Create(10, RoundKind.Review, RoundOutcome.Errored, "Rita", "SECRETERROR"),
			TestRound.Create(11, RoundKind.Review, RoundOutcome.Approved, "Rita", "SECRETAPPROVAL2", "SECRETAPPROVALREPORT2"),
		];
	}

	private static string Build(WorkCard card, RoundKind kind, CardRound[] history)
	{
		return CardBriefingBuilder.Build(card, kind, history.Length + 1, history, BriefingSections.TargetBranch);
	}

	[Fact]
	public void Build_OfAChallenge_ShowsNothingAReviewerSaid()
	{
		string briefing = Build(Card(), RoundKind.Challenge, History());

		Assert.DoesNotContain("SECRET", briefing, StringComparison.Ordinal);
		Assert.DoesNotContain("Rita", briefing, StringComparison.Ordinal);
		Assert.All(["THIRDWORKREPORT", "LASTGATEREPORT", "FIRSTWORKNOTE"], text => Assert.Contains(text, briefing, StringComparison.Ordinal));
	}

	[Fact]
	public void Build_OfAChallenge_SaysOnlyWhatBecameOfEachEarlierFinding()
	{
		CardRound[] history =
		[
			.. History(),
			TestRound.Create(12, RoundKind.Challenge, RoundOutcome.Challenged, "Chuck", "DISMISSEDFINDING"),
			TestRound.Create(13, RoundKind.ProofCheck, RoundOutcome.Dismissed, "Rita", "SECRETDISMISSAL"),
			TestRound.Create(14, RoundKind.Merge, RoundOutcome.Conflicted, note: "Conflict"),
			TestRound.Create(15, RoundKind.Resolve, RoundOutcome.Resolved, "Merger", "Combined"),
			TestRound.Create(16, RoundKind.Challenge, RoundOutcome.Unproven, "Chuck", "UNPROVENFINDING"),
		];

		string briefing = Build(Card(), RoundKind.Challenge, history);

		string earlier = BriefingSections.Get(briefing, "Earlier challenges");
		Assert.Contains("Upheld: Round 6", earlier, StringComparison.Ordinal);
		Assert.Contains("Dismissed: Round 12", earlier, StringComparison.Ordinal);
		Assert.Contains("Not proven: Round 16", earlier, StringComparison.Ordinal);
		Assert.All(["UPHELDFINDING", "UPHELDPROOF", "DISMISSEDFINDING", "UNPROVENFINDING"], text => Assert.Contains(text, earlier, StringComparison.Ordinal));
		Assert.DoesNotContain("SECRET", briefing, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(CardChallenge.ChallengersChoice, true)]
	[InlineData(CardChallenge.Always, false)]
	public void Build_OfAChallenge_OffersToDeclineOnlyWhenTheCardAllowsIt(CardChallenge challenge, bool mayDecline)
	{
		string briefing = Build(Card(challenge), RoundKind.Challenge, History());

		Assert.Equal(mayDecline, briefing.Contains("- `declined`", StringComparison.Ordinal));
		Assert.Equal(!mayDecline, briefing.Contains("you cannot decline it", StringComparison.Ordinal));
		Assert.Contains("does not stop the card", briefing, StringComparison.Ordinal);
		Assert.Contains("\"proof\"", briefing, StringComparison.Ordinal);
	}

	[Fact]
	public void Build_OfAProofCheck_QuotesTheLatestFindingWithItsProof()
	{
		string proof = "HEAD" + new string('x', 20_000) + "TAIL";
		CardRound[] history = [.. History(), TestRound.Create(12, RoundKind.Challenge, RoundOutcome.Challenged, "Chuck", "LATESTFINDING", proof)];

		string finding = BriefingSections.Get(Build(Card(), RoundKind.ProofCheck, history), "The finding");

		Assert.Contains("LATESTFINDING", finding, StringComparison.Ordinal);
		Assert.Contains(proof, finding, StringComparison.Ordinal);
		Assert.DoesNotContain("UPHELDFINDING", finding, StringComparison.Ordinal);
	}

	[Fact]
	public void Build_AfterALongFindingWithALongProof_KeepsTheStartAndTheEndOfBothForTheProofCheckAndTheWorker()
	{
		(RoundResult _, string? report) = PipelineContract.WithProof(RoundKind.Challenge, RoundResult.Failed, "FINDSTART" + new string('f', 25_000) + "FINDEND", "PROOFSTART" + new string('p', 50_000) + "PROOFEND");
		CardRound[] history = [.. History(), TestRound.Create(12, RoundKind.Challenge, RoundOutcome.Challenged, "Chuck", "Note", report)];

		string check = Build(Card(), RoundKind.ProofCheck, history);
		string work = Build(Card(), RoundKind.Work, [.. history, TestRound.Create(13, RoundKind.ProofCheck, RoundOutcome.Upheld, "Rita", "Valid")]);

		foreach (string briefing in new[] { check, work })
		{
			Assert.All(["FINDSTART", "FINDEND", "## Proof\n\nPROOFSTART", "PROOFEND"], text => Assert.Contains(text, briefing.ReplaceLineEndings("\n"), StringComparison.Ordinal));
		}
	}

	[Fact]
	public void Build_OfAReviewAfterAnUpheldFinding_QuotesTheFindingAndTheRulingBesideTheEarlierRejection()
	{
		string previous = BriefingSections.Get(Build(Card(), RoundKind.Review, History()[..9]), "Previous review findings");

		Assert.True(previous.IndexOf("SECRETREJECTIONREPORT", StringComparison.Ordinal) is >= 0 and int rejection && rejection < previous.IndexOf("UPHELDPROOF", StringComparison.Ordinal) && previous.Contains("SECRETRULINGREPORT", StringComparison.Ordinal), previous);
	}

	[Fact]
	public void Build_OfAReviewWhoseReportsDoNotAllFit_ShortensEachAndKeepsTheUpheldFindingAndTheStartOfItsProof()
	{
		(RoundResult _, string? finding) = PipelineContract.WithProof(RoundKind.Challenge, RoundResult.Failed, Report("FINDING", 4_000), Report("PROOF", 11_000));
		WorkCard card = Card();
		card.Description = new string('d', PyxieLimits.MaxDescriptionLength);
		CardRound[] history =
		[
			TestRound.Create(1, RoundKind.Work, RoundOutcome.Completed),
			TestRound.Create(2, RoundKind.Review, RoundOutcome.Rejected, "Rita", "Rejected", Report("REJECTION", 12_000)),
			TestRound.Create(3, RoundKind.Work, RoundOutcome.Completed),
			TestRound.Create(4, RoundKind.Review, RoundOutcome.Approved, "Rita"),
			TestRound.Create(5, RoundKind.Challenge, RoundOutcome.Challenged, "Chuck", "FINDINGNOTE", finding),
			TestRound.Create(6, RoundKind.ProofCheck, RoundOutcome.Upheld, "Rita", "Valid", Report("RULING", 10_000)),
			TestRound.Create(7, RoundKind.Work, RoundOutcome.Completed, "Wanda", "Fixed", Report("WORK", 15_000)),
			TestRound.Create(8, RoundKind.Gate, RoundOutcome.Passed, note: "Passed", report: Report("GATES", 15_000)),
		];

		string briefing = Build(card, RoundKind.Review, history);

		Assert.True(briefing.Length <= PyxieLimits.MaxBriefingLength, $"The briefing has {briefing.Length} characters.");
		string[] kept = ["FINDINGNOTE", "## Proof", .. new[] { "REJECTION", "FINDING", "PROOF", "RULING", "WORK", "GATES" }.SelectMany(name => new[] { name + "START", name + "END" })];
		Assert.All(kept, text => Assert.Contains(text, briefing, StringComparison.Ordinal));
	}

	private static string Report(string name, int length)
	{
		return $"{name}START{new string('x', length - (2 * name.Length) - 8)}{name}END";
	}

	[Fact]
	public void Build_OfWorkAfterAnUpheldFinding_QuotesTheFindingItsProofAndTheRuling()
	{
		string reason = BriefingSections.Get(Build(Card(), RoundKind.Work, History()[..7]), "Why this card came back");

		Assert.All(["UPHELDFINDING", "UPHELDPROOF", "SECRETRULING", "SECRETRULINGREPORT"], text => Assert.Contains(text, reason, StringComparison.Ordinal));
	}

	[Theory]
	[InlineData("PREVIOUS_FINDINGS")]
	[InlineData("FINDING")]
	public void Validate_OfAChallengerTemplate_OffersNoTokenThatCarriesAReview(string token)
	{
		string? problem = InstructionRenderer.Validate($"{{{token}}}", RoundKind.Challenge);

		Assert.NotNull(problem);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(2)]
	public void Example_OfTheBuiltInChallenger_RendersEveryScenarioWithinTheLimit(int scenario)
	{
		Assert.True(InstructionTemplates.Default.Challenger.Length <= PyxieLimits.MaxInstructionTemplateLength, "The built-in text must fit the editor.");
		string briefing = InstructionRenderer.Preview(InstructionTemplates.Default.Challenger, RoundKind.Challenge, scenario);

		Assert.DoesNotContain("{#", briefing, StringComparison.Ordinal);
		Assert.Contains("## Proof", briefing, StringComparison.Ordinal);
	}
}
