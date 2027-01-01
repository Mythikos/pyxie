using Pyxie.Data.Entities;
using Pyxie.Data.Enums;

namespace Pyxie.Data.Services.Rules;

/// <summary>Owns the pipeline's state machine. The pipeline never names lanes: it reports a <see cref="RoundResult"/> for the round it is running, <see cref="OutcomeOf"/> turns it into the round's outcome, and <see cref="Next"/> decides what follows from the outcome and the card's progress. Work leads to the gates, passing gates lead to review, approval leads to the challenge, work that stands up to it is merged, and the merge completes the card. A finding the challenger proves goes to the reviewer, who judges the proof, or straight back to the worker when the card has no reviewer. A merge conflict goes to the project's merge agent, whose resolution goes through the gates and the review again, or back to the worker when the project has no merge agent. A setback (a send-back or a recoverable error) uses an attempt, and a setback on the last attempt or a blocked round stops the card in Error. See <c>docs/pipeline.md</c>.</summary>
public static class PipelineRules
{
	/// <summary>The note recorded on a gate round that was skipped.</summary>
	public const string NoGatesNote = "No gates are enabled.";

	/// <summary>The note recorded on a review round that was skipped.</summary>
	public const string NoReviewerNote = "No reviewer is assigned.";

	/// <summary>The note recorded on a challenge round that was skipped because the card is never challenged.</summary>
	public const string NotChallengedNote = "This card is not challenged.";

	/// <summary>The note recorded on a challenge round that was skipped because the project has no challenger.</summary>
	public const string NoChallengerNote = "No challenger is chosen.";

	/// <summary>Gets the lanes in which the pipeline owns a card, in pipeline order. People can only review cards in these lanes.</summary>
	public static IReadOnlyList<CardLane> ActiveLanes { get; } = Array.AsReadOnly<CardLane>([CardLane.InProgress, CardLane.Gates, CardLane.Review, CardLane.Challenge]);

	/// <summary>Determines whether the pipeline owns cards in a lane.</summary>
	/// <param name="lane">The lane.</param>
	/// <returns><see langword="true"/> for In Progress, Gates, Review, and Challenge.</returns>
	public static bool IsActive(CardLane lane)
	{
		return ActiveLanes.Contains(lane);
	}

	/// <summary>Gets the lane in which rounds of a kind run. Merge rounds run in Challenge, the last stage before Complete, so a card never goes back to an earlier lane to merge. Resolve rounds run in In Progress: a resolution is new work on the card.</summary>
	/// <param name="kind">The round kind.</param>
	/// <returns>The lane a card is in while such a round runs.</returns>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a defined round kind.</exception>
	public static CardLane LaneOf(RoundKind kind)
	{
		return kind switch
		{
			RoundKind.Work or RoundKind.Resolve => CardLane.InProgress,
			RoundKind.Gate => CardLane.Gates,
			RoundKind.Review => CardLane.Review,
			RoundKind.Challenge or RoundKind.ProofCheck or RoundKind.Merge => CardLane.Challenge,
			_ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown round kind."),
		};
	}

	/// <summary>Decides the outcome of a round from the result the pipeline reported.</summary>
	/// <param name="kind">The kind of the round that finished.</param>
	/// <param name="result">What the pipeline reported.</param>
	/// <returns>The outcome, or <see langword="null"/> when the result is not valid for the round kind (a work or resolve round cannot fail; only a merge can be outdated; only a challenge can be declined or unproven) or either value is undefined.</returns>
	public static RoundOutcome? OutcomeOf(RoundKind kind, RoundResult result)
	{
		if (!Enum.IsDefined(kind))
		{
			return null;
		}

		return (kind, result) switch
		{
			(RoundKind.Work, RoundResult.Succeeded) => RoundOutcome.Completed,
			(RoundKind.Gate, RoundResult.Succeeded) => RoundOutcome.Passed,
			(RoundKind.Gate, RoundResult.Failed) => RoundOutcome.Failed,
			(RoundKind.Review, RoundResult.Succeeded) => RoundOutcome.Approved,
			(RoundKind.Review, RoundResult.Failed) => RoundOutcome.Rejected,
			(RoundKind.Merge, RoundResult.Succeeded) => RoundOutcome.Merged,
			(RoundKind.Merge, RoundResult.Failed) => RoundOutcome.Conflicted,
			(RoundKind.Merge, RoundResult.Outdated) => RoundOutcome.Outdated,
			(RoundKind.Resolve, RoundResult.Succeeded) => RoundOutcome.Resolved,
			(RoundKind.Challenge, RoundResult.Succeeded) => RoundOutcome.Held,
			(RoundKind.Challenge, RoundResult.Failed) => RoundOutcome.Challenged,
			(RoundKind.Challenge, RoundResult.Declined) => RoundOutcome.Declined,
			(RoundKind.Challenge, RoundResult.Unproven) => RoundOutcome.Unproven,
			(RoundKind.ProofCheck, RoundResult.Failed) => RoundOutcome.Upheld,
			(RoundKind.ProofCheck, RoundResult.Succeeded) => RoundOutcome.Dismissed,
			(_, RoundResult.Errored) => RoundOutcome.Errored,
			(_, RoundResult.Blocked) => RoundOutcome.Blocked,
			_ => null,
		};
	}

	/// <summary>Determines whether a round that ends with an outcome must say why, so history and the next briefing can explain it.</summary>
	/// <param name="outcome">The outcome.</param>
	/// <returns><see langword="true"/> for failed, rejected, conflicted, errored, and blocked rounds, and for every outcome of a challenge or a proof check except held.</returns>
	public static bool RequiresNote(RoundOutcome outcome)
	{
		return outcome.IsSetback() || outcome is RoundOutcome.Blocked or RoundOutcome.Challenged or RoundOutcome.Unproven or RoundOutcome.Declined or RoundOutcome.Dismissed;
	}

	/// <summary>Decides what follows a finished round.</summary>
	/// <param name="kind">The kind of the round that finished.</param>
	/// <param name="outcome">Its outcome. <see cref="RoundOutcome.Skipped"/> is valid for gate, review, and challenge rounds.</param>
	/// <param name="progress">The card's progress, with the finished round already part of its history.</param>
	/// <returns>The next step.</returns>
	/// <exception cref="ArgumentException">The outcome does not follow from a round of that kind, or it is <see cref="RoundOutcome.Interrupted"/>, which resumes the same round instead.</exception>
	public static PipelineStep Next(RoundKind kind, RoundOutcome outcome, CardProgress progress)
	{
		int attempt = progress.Attempt;

		return (kind, outcome) switch
		{
			(RoundKind.Work, RoundOutcome.Completed) => PipelineStep.Open(RoundKind.Gate, attempt),
			(RoundKind.Gate, RoundOutcome.Passed or RoundOutcome.Skipped) => PipelineStep.Open(AfterGates(progress), attempt),
			(RoundKind.Review, RoundOutcome.Approved or RoundOutcome.Skipped) => PipelineStep.Open(RoundKind.Challenge, attempt),
			(RoundKind.Challenge, RoundOutcome.Held or RoundOutcome.Declined or RoundOutcome.Unproven or RoundOutcome.Skipped) => PipelineStep.Open(RoundKind.Merge, attempt),
			(RoundKind.Challenge, RoundOutcome.Challenged) => progress.HasReviewer ? PipelineStep.Open(RoundKind.ProofCheck, attempt) : Setback(RoundKind.Work, progress),
			(RoundKind.ProofCheck, RoundOutcome.Dismissed) => PipelineStep.Open(RoundKind.Merge, attempt),
			(RoundKind.Merge, RoundOutcome.Outdated) => PipelineStep.Open(RoundKind.Gate, attempt),
			(RoundKind.Merge, RoundOutcome.Merged) => PipelineStep.Complete(attempt),
			(RoundKind.Merge, RoundOutcome.Conflicted) => Setback(progress.HasMerger ? RoundKind.Resolve : RoundKind.Work, progress),
			(RoundKind.Resolve, RoundOutcome.Resolved) => PipelineStep.Open(RoundKind.Gate, attempt),
			(RoundKind.Gate, RoundOutcome.Failed) or (RoundKind.Review, RoundOutcome.Rejected) or (RoundKind.ProofCheck, RoundOutcome.Upheld) => Setback(RoundKind.Work, progress),
			(_, RoundOutcome.Errored) when Enum.IsDefined(kind) => Setback(kind, progress),
			(_, RoundOutcome.Blocked) when Enum.IsDefined(kind) => PipelineStep.Stop(kind, attempt),
			_ => throw new ArgumentException($"A {kind} round cannot end {outcome}.", nameof(outcome)),
		};
	}

	/// <summary>Gets the kind of round a stage opens as. A resolve stage opens a work round when the project has no merge agent, which happens when the merge agent was removed after the card stopped at, or was interrupted in, a resolve round: the worker then resolves the conflict, as it does in a project that never had a merge agent. A proof check opens a work round when the card has no reviewer, because nobody else can judge the proof. A merge opens the challenge when the latest work still needs one, which happens when a person set a card that had stopped at its merge to be challenged.</summary>
	/// <param name="kind">The stage about to open.</param>
	/// <param name="progress">The card's progress.</param>
	/// <returns>The kind of round to open.</returns>
	public static RoundKind KindToOpen(RoundKind kind, CardProgress progress)
	{
		return kind switch
		{
			RoundKind.Resolve when !progress.HasMerger => RoundKind.Work,
			RoundKind.ProofCheck when !progress.HasReviewer => RoundKind.Work,
			RoundKind.Merge when progress.ChallengeStanding == ChallengeStanding.Open && SkipReason(RoundKind.Challenge, progress) is null => RoundKind.Challenge,
			_ => kind,
		};
	}

	/// <summary>Gives the reason a stage does not apply to a card, so its round is recorded as skipped instead of run.</summary>
	/// <param name="kind">The round about to open.</param>
	/// <param name="progress">The card's progress.</param>
	/// <returns><see cref="NoGatesNote"/> for a gate round without an enabled gate, <see cref="NoReviewerNote"/> for a review round without a reviewer, <see cref="NotChallengedNote"/> for a challenge round of a card that is never challenged, <see cref="NoChallengerNote"/> for a challenge round left to the choice of a challenger the project does not have, otherwise <see langword="null"/>. A card that is always challenged is never skipped: without a challenger the round cannot open, and the pipeline records it as blocked.</returns>
	public static string? SkipReason(RoundKind kind, CardProgress progress)
	{
		return kind switch
		{
			RoundKind.Gate when !progress.HasGates => NoGatesNote,
			RoundKind.Review when !progress.HasReviewer => NoReviewerNote,
			RoundKind.Challenge when progress.Challenge == CardChallenge.Never => NotChallengedNote,
			RoundKind.Challenge when progress.Challenge == CardChallenge.ChallengersChoice && !progress.HasChallenger => NoChallengerNote,
			_ => null,
		};
	}

	/// <summary>Determines whether the card's latest work was approved, or its review skipped, with no round since that changed the work: a work round, or a resolve round, whose resolution is the merge agent's own work. Pyxie's own merge of a target branch that merged cleanly keeps the approval; the gates check it.</summary>
	/// <param name="rounds">The card's rounds, in any order.</param>
	/// <returns><see langword="true"/> when an approved or skipped review round follows the latest work or resolve round.</returns>
	public static bool IsApprovedSinceLastWork(IEnumerable<CardRound> rounds)
	{
		foreach (CardRound round in rounds.OrderByDescending(round => round.Sequence))
		{
			if (round.Kind.ChangesWork())
			{
				return false;
			}

			if (round is { Kind: RoundKind.Review, Outcome: RoundOutcome.Approved or RoundOutcome.Skipped })
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>Determines where the challenge of the card's latest work stands. A work or resolve round changes the work, so it opens the challenge again; Pyxie's own merge of a target branch that merged cleanly keeps it, as it keeps the approval. A challenge that was skipped, or that the challenger declined, settles the work only while the card's setting still allows that: once a person asks for a challenge the card did not get, it is open again.</summary>
	/// <param name="rounds">The card's rounds, in any order.</param>
	/// <param name="challenge">The card's challenge setting.</param>
	/// <returns>Where the challenge stands.</returns>
	public static ChallengeStanding ChallengeStandingOf(IEnumerable<CardRound> rounds, CardChallenge challenge)
	{
		foreach (CardRound round in rounds.OrderByDescending(round => round.Sequence))
		{
			if (round.Kind.ChangesWork())
			{
				return ChallengeStanding.Open;
			}

			switch (round.Outcome)
			{
				case RoundOutcome.Held or RoundOutcome.Unproven or RoundOutcome.Dismissed:
					return ChallengeStanding.Settled;

				case RoundOutcome.Declined:
					return challenge == CardChallenge.Always ? ChallengeStanding.Open : ChallengeStanding.Settled;

				case RoundOutcome.Skipped when round.Kind == RoundKind.Challenge:
					return challenge == CardChallenge.Never ? ChallengeStanding.Settled : ChallengeStanding.Open;

				case RoundOutcome.Challenged:
					return ChallengeStanding.AwaitingProofCheck;

				default:
					break;
			}
		}

		return ChallengeStanding.Open;
	}

	/// <summary>Determines what became of a finding the challenger proved. Only the rounds up to the next work or resolve round say so: that round changes the work, so whatever follows it is about other work.</summary>
	/// <param name="finding">The sequence of the round that ended <see cref="RoundOutcome.Challenged"/>.</param>
	/// <param name="rounds">The card's rounds, in any order, with the round that is about to open when there is one: a work round that opens is what sends an unchecked finding to the worker.</param>
	/// <returns>Where the finding stands.</returns>
	public static FindingStanding FindingStandingOf(int finding, IEnumerable<RoundStep> rounds)
	{
		bool hasProofCheck = false;
		foreach (RoundStep round in rounds.Where(round => round.Sequence > finding).OrderBy(round => round.Sequence))
		{
			if (round.Kind.ChangesWork())
			{
				return FindingStanding.SentToWorker;
			}

			switch (round.Outcome)
			{
				case RoundOutcome.Upheld:
					return FindingStanding.Upheld;

				case RoundOutcome.Dismissed:
					return FindingStanding.Dismissed;

				default:
					hasProofCheck |= round.Kind == RoundKind.ProofCheck;
					break;
			}
		}

		// A proof check opens in the same write that records the finding. Without one the card has no reviewer, and it may have stopped on its last attempt before the worker got the finding.
		return hasProofCheck ? FindingStanding.AwaitingRuling : FindingStanding.SentToWorker;
	}

	// Passing gates lead to whatever the latest work still needs: its review, its challenge, the check of a finding's proof, or only the merge.
	private static RoundKind AfterGates(CardProgress progress)
	{
		if (!progress.ApprovedSinceLastWork)
		{
			return RoundKind.Review;
		}

		return progress.ChallengeStanding switch
		{
			ChallengeStanding.Settled => RoundKind.Merge,
			ChallengeStanding.AwaitingProofCheck => RoundKind.ProofCheck,
			_ => RoundKind.Challenge,
		};
	}

	// A setback uses the attempt that just ended: the next one opens unless that was the last, and then the card stops, resuming at the same stage after a retry.
	private static PipelineStep Setback(RoundKind next, CardProgress progress)
	{
		return progress.Attempt >= progress.AttemptLimit ? PipelineStep.Stop(next, progress.Attempt) : PipelineStep.Open(next, progress.Attempt + 1);
	}
}
