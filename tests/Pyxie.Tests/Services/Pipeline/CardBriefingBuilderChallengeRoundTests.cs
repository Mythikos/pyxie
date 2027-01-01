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
			TestRound.Create(6, RoundKind.Challenge, RoundOutcome.Challenged, "Chuck", "UPHELDFINDING", proof: "UPHELDPROOF"),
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

		string earlier = BriefingSections.GetUntil(briefing, "Earlier challenges", "History");
		Assert.Contains("Upheld: Round 6", earlier, StringComparison.Ordinal);
		Assert.Contains("Dismissed: Round 12", earlier, StringComparison.Ordinal);
		Assert.Contains("Not proven: Round 16", earlier, StringComparison.Ordinal);
		Assert.All(["UPHELDFINDING", "UPHELDPROOF", "DISMISSEDFINDING", "UNPROVENFINDING"], text => Assert.Contains(text, earlier, StringComparison.Ordinal));
		Assert.DoesNotContain("SECRET", briefing, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("ProofCheck:Blocked Work:Completed", "Sent to the worker:")]
	[InlineData("Work:Completed", "Sent to the worker:")]
	[InlineData("ProofCheck:Errored ProofCheck:Upheld Work:Completed", "Upheld:")]
	[InlineData("ProofCheck:Blocked", "Not checked yet:")]
	public void Build_OfAChallenge_SaysThatAFindingWentToTheWorkerOnlyWhenItDid(string afterTheFinding, string expected)
	{
		string briefing = Build(Card(), RoundKind.Challenge, AfterAFinding(afterTheFinding));

		Assert.Contains($"{expected} Round 2", BriefingSections.GetUntil(briefing, "Earlier challenges", "History"), StringComparison.Ordinal);
		Assert.DoesNotContain("SECRET", briefing, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("ProofCheck:Blocked")]
	[InlineData("ProofCheck:Errored ProofCheck:Interrupted")]
	[InlineData("ProofCheck:Blocked Work:Errored")]
	public void Build_OfWorkAfterAFindingNobodyRuledOn_QuotesTheFindingAsTheSetback(string afterTheFinding)
	{
		string briefing = Build(Card(), RoundKind.Work, AfterAFinding(afterTheFinding));

		Assert.All(["UNRULEDFINDING", "UNRULEDPROOF"], text => Assert.Contains(text, BriefingSections.GetUntil(briefing, "Why this card came back", "History"), StringComparison.Ordinal));
	}

	[Fact]
	public void Build_OfAReviewAfterAFindingNobodyRuledOn_QuotesTheFindingAmongThePreviousOnes()
	{
		string briefing = Build(Card(), RoundKind.Review, AfterAFinding("ProofCheck:Blocked Work:Completed Gate:Passed"));

		Assert.All(["UNRULEDFINDING", "UNRULEDPROOF"], text => Assert.Contains(text, BriefingSections.GetUntil(briefing, "Previous review findings", "History"), StringComparison.Ordinal));
	}

	private static CardRound[] AfterAFinding(string afterTheFinding)
	{
		return
		[
			TestRound.Create(1, RoundKind.Work, RoundOutcome.Completed, "Wanda"),
			TestRound.Create(2, RoundKind.Challenge, RoundOutcome.Challenged, "Chuck", "UNRULEDFINDING", proof: "UNRULEDPROOF"),
			.. RoundSteps.Parse(afterTheFinding).Select((round, index) => TestRound.Create(index + 3, round.Kind, round.Outcome, note: round.Kind == RoundKind.ProofCheck ? "SECRET" : null)),
		];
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
		CardRound[] history = [.. History(), TestRound.Create(12, RoundKind.Challenge, RoundOutcome.Challenged, "Chuck", "LATESTFINDING", proof: proof)];

		string finding = BriefingSections.Get(Build(Card(), RoundKind.ProofCheck, history), "The finding");
		string quoted = BriefingSections.Get(Build(Card(), RoundKind.ProofCheck, history), "Proof");

		Assert.Contains("LATESTFINDING", finding, StringComparison.Ordinal);
		Assert.Contains(proof, quoted, StringComparison.Ordinal);
		Assert.DoesNotContain("UPHELDFINDING", finding, StringComparison.Ordinal);
	}

	[Fact]
	public void Build_OfAProofCheckOrAChallenge_SaysWhatToDoAboutFilesThatAreNotSupplied()
	{
		string check = Build(Card(), RoundKind.ProofCheck, [.. History(), TestRound.Create(12, RoundKind.Challenge, RoundOutcome.Challenged, "Chuck", "Finding", proof: "see repro.sh")]);

		Assert.Contains("`notSupplied`", check, StringComparison.Ordinal);
		Assert.Contains("`omittedEvidence`", check, StringComparison.Ordinal);
		Assert.Contains("or does not mention it at all", check, StringComparison.Ordinal);
		Assert.Contains("is not a reason to dismiss it", check, StringComparison.Ordinal);
		Assert.Contains("report `blocked` and name the file", check, StringComparison.Ordinal);
		Assert.Contains("Attach again any file from an earlier round that the proof relies on", Build(Card(), RoundKind.Challenge, History()), StringComparison.Ordinal);
	}

	// The finding has a proof heading of its own, in every line ending, which must not be mistaken for where the proof starts.
	[Theory]
	[InlineData("FINDSTART", 25_000, 50_000)]
	[InlineData("FINDSTART\n\n## Proof\n\nin the finding", 25_000, 50_000)]
	[InlineData("## Proof\n\nFINDSTART", 25_000, 50_000)]
	[InlineData("FINDSTART\r\n\r\n## Proof\r\n\r\nin the finding", 100_000, 100_000)]
	[InlineData("FINDSTART\n\n## Proof\n\nin the finding", 100, 100_000)]
	[InlineData("FINDSTART\n\n## Proof\n\nin the finding", 100_000, 100)]
	public void Build_AfterALongFindingWithALongProof_KeepsTheStartAndTheEndOfBothForEveryRoundThatQuotesIt(string findingStart, int findingLength, int proofLength)
	{
		CardRound[] history = [.. History(), TestRound.Create(12, RoundKind.Challenge, RoundOutcome.Challenged, "Chuck", "Note", findingStart + new string('f', findingLength) + "FINDEND", proof: "PROOFSTART" + new string('p', proofLength) + "PROOFEND")];
		CardRound[] upheld = [.. history, TestRound.Create(13, RoundKind.ProofCheck, RoundOutcome.Upheld, "Rita", "Valid")];
		CardRound[] reworked = [.. upheld, TestRound.Create(14, RoundKind.Work, RoundOutcome.Completed, "Wanda")];

		string[] briefings = [Build(Card(), RoundKind.ProofCheck, history), Build(Card(), RoundKind.Work, history), Build(Card(), RoundKind.Work, upheld), Build(Card(), RoundKind.Review, reworked), Build(Card(), RoundKind.Challenge, reworked)];

		foreach (string briefing in briefings)
		{
			Assert.All(["FINDSTART", "FINDEND\n\n## Proof\n\nPROOFSTART", "PROOFEND"], text => Assert.Contains(text, briefing.ReplaceLineEndings("\n"), StringComparison.Ordinal));
		}
	}

	[Theory]
	[InlineData(25_000, 50_000, 10_000, 20_000)]
	[InlineData(5_000, 50_000, 5_000, 25_000)]
	[InlineData(50_000, 5_000, 25_000, 5_000)]
	public void Build_OfAProofCheck_GivesAThirdToTheFindingAndTheRestToTheProofAndEitherWhatTheOtherLeaves(int findingLength, int proofLength, int expectedFinding, int expectedProof)
	{
		CardRound[] history = [TestRound.Create(1, RoundKind.Challenge, RoundOutcome.Challenged, report: new string('~', findingLength), proof: new string('^', proofLength))];

		string briefing = Build(Card(), RoundKind.ProofCheck, history);

		// What is not of either text is the headings, the line that names the round, and the markers of what was cut.
		Assert.InRange(briefing.Count(character => character == '~'), expectedFinding - 200, expectedFinding);
		Assert.InRange(briefing.Count(character => character == '^'), expectedProof - 200, expectedProof);
	}

	[Fact]
	public void Build_OfAFindingRecordedWithTheProofInItsReport_QuotesItAsAnOrdinaryReport()
	{
		string report = "FINDSTART" + new string('f', 20_000) + "\n\n## Proof\n\nPROOFSTART" + new string('p', 20_000) + "PROOFEND";
		CardRound[] history = [TestRound.Create(1, RoundKind.Challenge, RoundOutcome.Challenged, "Chuck", "Note", report)];

		string check = Build(Card(), RoundKind.ProofCheck, history);

		Assert.Contains(ReportText.Excerpt(report, 30_000, 10_000), check, StringComparison.Ordinal);
	}

	[Fact]
	public void Build_OfAReviewAfterAnUpheldFinding_QuotesTheFindingAndTheRulingBesideTheEarlierRejection()
	{
		string previous = BriefingSections.GetUntil(Build(Card(), RoundKind.Review, History()[..9]), "Previous review findings", "History");

		Assert.True(previous.IndexOf("SECRETREJECTIONREPORT", StringComparison.Ordinal) is >= 0 and int rejection && rejection < previous.IndexOf("UPHELDPROOF", StringComparison.Ordinal) && previous.Contains("SECRETRULINGREPORT", StringComparison.Ordinal), previous);
	}

	[Fact]
	public void Build_OfAReviewWhoseReportsDoNotAllFit_ShortensEachAndKeepsTheUpheldFindingAndTheStartOfItsProof()
	{
		WorkCard card = Card();
		card.Description = new string('d', PyxieLimits.MaxDescriptionLength);
		CardRound[] history =
		[
			TestRound.Create(1, RoundKind.Work, RoundOutcome.Completed),
			TestRound.Create(2, RoundKind.Review, RoundOutcome.Rejected, "Rita", "Rejected", Report("REJECTION", 12_000)),
			TestRound.Create(3, RoundKind.Work, RoundOutcome.Completed),
			TestRound.Create(4, RoundKind.Review, RoundOutcome.Approved, "Rita"),
			TestRound.Create(5, RoundKind.Challenge, RoundOutcome.Challenged, "Chuck", "FINDINGNOTE", Report("FINDING", 6_000), proof: Report("PROOF", 11_000)),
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
		string reason = BriefingSections.GetUntil(Build(Card(), RoundKind.Work, History()[..7]), "Why this card came back", "History");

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
		string briefing = InstructionRenderer.Preview(InstructionTemplates.Default.Challenger, RoundKind.Challenge, scenario, CardChallenge.ChallengersChoice);

		Assert.DoesNotContain("{#", briefing, StringComparison.Ordinal);
		Assert.Contains("## Proof", briefing, StringComparison.Ordinal);
	}
}
