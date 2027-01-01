using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services.Rules;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Services;

/// <summary>What the state machine does around the challenge: what follows each way a challenge or a proof check can end, what the gates lead to, when a stage is skipped, and what became of each finding.</summary>
public sealed class PipelineRulesChallengeTests
{
	private static CardProgress Progress(int attempt = 1, int limit = 3, bool hasReviewer = true, bool approved = true, CardChallenge challenge = CardChallenge.ChallengersChoice, bool hasChallenger = true, ChallengeStanding standing = ChallengeStanding.Open)
	{
		return new CardProgress(attempt, limit, HasGates: true, hasReviewer, HasMerger: true, approved, challenge, hasChallenger, standing);
	}

	private static CardRound[] Rounds(params (RoundKind Kind, RoundOutcome? Outcome)[] rounds)
	{
		return [.. rounds.Select((round, index) => TestRound.Create(index + 1, round.Kind, round.Outcome))];
	}

	[Theory]
	[InlineData(RoundOutcome.Held)]
	[InlineData(RoundOutcome.Declined)]
	[InlineData(RoundOutcome.Unproven)]
	[InlineData(RoundOutcome.Skipped)]
	public void Next_AfterAChallengeThatProvedNothing_OpensTheMergeOnTheSameAttemptEvenOnTheLastOne(RoundOutcome outcome)
	{
		Assert.Equal(PipelineStep.Open(RoundKind.Merge, 3), PipelineRules.Next(RoundKind.Challenge, outcome, Progress(attempt: 3, limit: 3)));
	}

	[Fact]
	public void Next_AfterAProvenFinding_OpensTheProofCheckOnTheSameAttemptEvenOnTheLastOne()
	{
		Assert.Equal(PipelineStep.Open(RoundKind.ProofCheck, 3), PipelineRules.Next(RoundKind.Challenge, RoundOutcome.Challenged, Progress(attempt: 3, limit: 3)));
	}

	[Fact]
	public void Next_AfterAProvenFindingOnACardWithoutAReviewer_IsASetbackForTheWorker()
	{
		Assert.Equal(PipelineStep.Open(RoundKind.Work, 2), PipelineRules.Next(RoundKind.Challenge, RoundOutcome.Challenged, Progress(attempt: 1, hasReviewer: false)));
		Assert.Equal(PipelineStep.Stop(RoundKind.Work, 3), PipelineRules.Next(RoundKind.Challenge, RoundOutcome.Challenged, Progress(attempt: 3, hasReviewer: false)));
	}

	[Fact]
	public void Next_AfterAnUpheldFinding_IsASetbackForTheWorker()
	{
		Assert.Equal(PipelineStep.Open(RoundKind.Work, 2), PipelineRules.Next(RoundKind.ProofCheck, RoundOutcome.Upheld, Progress(attempt: 1)));
		Assert.Equal(PipelineStep.Stop(RoundKind.Work, 3), PipelineRules.Next(RoundKind.ProofCheck, RoundOutcome.Upheld, Progress(attempt: 3)));
	}

	[Fact]
	public void Next_AfterADismissedFinding_OpensTheMergeOnTheSameAttempt()
	{
		Assert.Equal(PipelineStep.Open(RoundKind.Merge, 3), PipelineRules.Next(RoundKind.ProofCheck, RoundOutcome.Dismissed, Progress(attempt: 3)));
	}

	[Theory]
	[InlineData(false, ChallengeStanding.Open, RoundKind.Review)]
	[InlineData(false, ChallengeStanding.Settled, RoundKind.Review)]
	[InlineData(true, ChallengeStanding.Open, RoundKind.Challenge)]
	[InlineData(true, ChallengeStanding.AwaitingProofCheck, RoundKind.ProofCheck)]
	[InlineData(true, ChallengeStanding.Settled, RoundKind.Merge)]
	public void Next_AfterTheGates_OpensWhateverTheLatestWorkStillNeeds(bool approved, ChallengeStanding standing, RoundKind expected)
	{
		Assert.Equal(PipelineStep.Open(expected, 2), PipelineRules.Next(RoundKind.Gate, RoundOutcome.Passed, Progress(attempt: 2, approved: approved, standing: standing)));
		Assert.Equal(PipelineStep.Open(expected, 2), PipelineRules.Next(RoundKind.Gate, RoundOutcome.Skipped, Progress(attempt: 2, approved: approved, standing: standing)));
	}

	[Theory]
	[InlineData(CardChallenge.Never, true, "This card is not challenged.")]
	[InlineData(CardChallenge.Never, false, "This card is not challenged.")]
	[InlineData(CardChallenge.ChallengersChoice, false, "No challenger is chosen.")]
	[InlineData(CardChallenge.ChallengersChoice, true, null)]
	[InlineData(CardChallenge.Always, true, null)]
	[InlineData(CardChallenge.Always, false, null)]
	public void SkipReason_OfAChallenge_FollowsTheCardsSettingAndNeverSkipsACardThatIsAlwaysChallenged(CardChallenge challenge, bool hasChallenger, string? expected)
	{
		Assert.Equal(expected, PipelineRules.SkipReason(RoundKind.Challenge, Progress(challenge: challenge, hasChallenger: hasChallenger)));
	}

	[Fact]
	public void SkipReason_OfAProofCheck_IsNullWhateverTheCardIsSetTo_BecauseAProvenFindingIsNotIgnored()
	{
		Assert.Null(PipelineRules.SkipReason(RoundKind.ProofCheck, Progress(challenge: CardChallenge.Never, hasChallenger: false)));
	}

	[Theory]
	[InlineData(true, RoundKind.ProofCheck)]
	[InlineData(false, RoundKind.Work)]
	public void KindToOpen_OfAProofCheck_IsWorkWithoutAReviewer(bool hasReviewer, RoundKind expected)
	{
		Assert.Equal(expected, PipelineRules.KindToOpen(RoundKind.ProofCheck, Progress(hasReviewer: hasReviewer, standing: ChallengeStanding.AwaitingProofCheck)));
	}

	[Theory]
	[InlineData(CardChallenge.Always, true, ChallengeStanding.Open, RoundKind.Challenge)]
	[InlineData(CardChallenge.Always, false, ChallengeStanding.Open, RoundKind.Challenge)]
	[InlineData(CardChallenge.ChallengersChoice, true, ChallengeStanding.Open, RoundKind.Challenge)]
	[InlineData(CardChallenge.ChallengersChoice, false, ChallengeStanding.Open, RoundKind.Merge)]
	[InlineData(CardChallenge.Never, true, ChallengeStanding.Open, RoundKind.Merge)]
	[InlineData(CardChallenge.Always, true, ChallengeStanding.Settled, RoundKind.Merge)]
	public void KindToOpen_OfAMerge_IsTheChallengeWhileTheWorkStillNeedsOne(CardChallenge challenge, bool hasChallenger, ChallengeStanding standing, RoundKind expected)
	{
		Assert.Equal(expected, PipelineRules.KindToOpen(RoundKind.Merge, Progress(challenge: challenge, hasChallenger: hasChallenger, standing: standing)));
	}

	[Theory]
	[InlineData(RoundOutcome.Held, CardChallenge.Always, ChallengeStanding.Settled)]
	[InlineData(RoundOutcome.Unproven, CardChallenge.Always, ChallengeStanding.Settled)]
	[InlineData(RoundOutcome.Declined, CardChallenge.ChallengersChoice, ChallengeStanding.Settled)]
	[InlineData(RoundOutcome.Declined, CardChallenge.Never, ChallengeStanding.Settled)]
	[InlineData(RoundOutcome.Declined, CardChallenge.Always, ChallengeStanding.Open)]
	[InlineData(RoundOutcome.Skipped, CardChallenge.Never, ChallengeStanding.Settled)]
	[InlineData(RoundOutcome.Skipped, CardChallenge.ChallengersChoice, ChallengeStanding.Open)]
	[InlineData(RoundOutcome.Skipped, CardChallenge.Always, ChallengeStanding.Open)]
	[InlineData(RoundOutcome.Challenged, CardChallenge.Never, ChallengeStanding.AwaitingProofCheck)]
	[InlineData(RoundOutcome.Errored, CardChallenge.Always, ChallengeStanding.Open)]
	[InlineData(RoundOutcome.Interrupted, CardChallenge.Always, ChallengeStanding.Open)]
	public void ChallengeStandingOf_ReadsTheLatestChallenge(RoundOutcome outcome, CardChallenge challenge, ChallengeStanding expected)
	{
		CardRound[] rounds = Rounds((RoundKind.Work, RoundOutcome.Completed), (RoundKind.Review, RoundOutcome.Approved), (RoundKind.Challenge, outcome));

		Assert.Equal(expected, PipelineRules.ChallengeStandingOf(rounds, challenge));
	}

	[Theory]
	[InlineData(RoundOutcome.Dismissed, ChallengeStanding.Settled)]
	[InlineData(RoundOutcome.Errored, ChallengeStanding.AwaitingProofCheck)]
	[InlineData(RoundOutcome.Blocked, ChallengeStanding.AwaitingProofCheck)]
	[InlineData(RoundOutcome.Interrupted, ChallengeStanding.AwaitingProofCheck)]
	public void ChallengeStandingOf_AFindingWaitsUntilItIsRuledOn(RoundOutcome proofCheck, ChallengeStanding expected)
	{
		CardRound[] rounds = Rounds((RoundKind.Work, RoundOutcome.Completed), (RoundKind.Challenge, RoundOutcome.Challenged), (RoundKind.ProofCheck, proofCheck));

		Assert.Equal(expected, PipelineRules.ChallengeStandingOf(rounds, CardChallenge.Always));
	}

	[Theory]
	[InlineData(RoundKind.Work, RoundOutcome.Completed)]
	[InlineData(RoundKind.Resolve, RoundOutcome.Resolved)]
	public void ChallengeStandingOf_IsOpenAgainOnceTheWorkChanged(RoundKind change, RoundOutcome outcome)
	{
		CardRound[] rounds = Rounds((RoundKind.Work, RoundOutcome.Completed), (RoundKind.Challenge, RoundOutcome.Held), (RoundKind.Merge, RoundOutcome.Conflicted), (change, outcome), (RoundKind.Gate, RoundOutcome.Passed));

		Assert.Equal(ChallengeStanding.Open, PipelineRules.ChallengeStandingOf(rounds, CardChallenge.Always));
	}

	[Fact]
	public void ChallengeStandingOf_StaysSettledThroughAnOutdatedMerge()
	{
		CardRound[] rounds = Rounds((RoundKind.Work, RoundOutcome.Completed), (RoundKind.Review, RoundOutcome.Approved), (RoundKind.Challenge, RoundOutcome.Held), (RoundKind.Merge, RoundOutcome.Outdated), (RoundKind.Gate, RoundOutcome.Passed));

		Assert.Equal(ChallengeStanding.Settled, PipelineRules.ChallengeStandingOf(rounds, CardChallenge.Always));
	}

	[Theory]
	[InlineData("Challenge:Challenged", FindingStanding.SentToWorker)]
	[InlineData("Challenge:Challenged Work:Open", FindingStanding.SentToWorker)]
	[InlineData("Challenge:Challenged ProofCheck:Open", FindingStanding.AwaitingRuling)]
	[InlineData("Challenge:Challenged ProofCheck:Blocked", FindingStanding.AwaitingRuling)]
	[InlineData("Challenge:Challenged ProofCheck:Errored", FindingStanding.AwaitingRuling)]
	[InlineData("Challenge:Challenged ProofCheck:Interrupted", FindingStanding.AwaitingRuling)]
	[InlineData("Challenge:Challenged ProofCheck:Blocked Work:Open", FindingStanding.SentToWorker)]
	[InlineData("Challenge:Challenged ProofCheck:Blocked Resolve:Resolved", FindingStanding.SentToWorker)]
	[InlineData("Challenge:Challenged ProofCheck:Errored ProofCheck:Upheld Work:Completed", FindingStanding.Upheld)]
	[InlineData("Challenge:Challenged ProofCheck:Dismissed Merge:Conflicted Work:Completed", FindingStanding.Dismissed)]
	public void FindingStandingOf_ReadsTheRoundsUntilTheWorkChanges(string history, FindingStanding expected)
	{
		Assert.Equal(expected, PipelineRules.FindingStandingOf(1, Steps(history)));
	}

	[Fact]
	public void FindingStandingOf_TellsEachFindingOfACardApartWhateverOrderTheRoundsArriveIn()
	{
		RoundStep[] steps = Steps("Challenge:Challenged ProofCheck:Upheld Work:Completed Challenge:Challenged ProofCheck:Blocked Work:Completed Challenge:Challenged ProofCheck:Dismissed Merge:Conflicted Resolve:Resolved Challenge:Challenged ProofCheck:Open");
		Array.Reverse(steps);

		Assert.Equal([FindingStanding.Upheld, FindingStanding.SentToWorker, FindingStanding.Dismissed, FindingStanding.AwaitingRuling], new[] { 1, 4, 7, 11 }.Select(finding => PipelineRules.FindingStandingOf(finding, steps)));
	}

	private static RoundStep[] Steps(string history)
	{
		return [.. RoundSteps.Parse(history).Select((round, index) => new RoundStep(index + 1, round.Kind, round.Outcome))];
	}
}
