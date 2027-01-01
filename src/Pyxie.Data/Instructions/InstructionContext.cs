using System.Globalization;
using System.Text;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Data.Services.Rules;

namespace Pyxie.Data.Instructions;

/// <summary>Selects the card facts and recorded round evidence available to a role. All instruction prose and optional section headings live in the templates.</summary>
internal static class InstructionContext
{
	internal static Dictionary<string, InstructionValue> Create(WorkCard card, RoundKind kind, int sequence, IReadOnlyCollection<CardRound> previous, string targetBranch)
	{
		List<CardRound> history = [.. previous.OrderBy(round => round.Sequence)];

		// The round this briefing is for is not part of the history yet, but a work round that opens is what sends an unchecked finding to the worker.
		RoundStep[] steps = [.. history.Select(RoundStep.From), new RoundStep(sequence, kind, null)];

		Dictionary<string, InstructionValue> values = new(StringComparer.Ordinal)
		{
			["CARD_ID"] = card.Id.ToString(CultureInfo.InvariantCulture),
			["CARD_NAME"] = card.Name,
			["CATEGORY"] = card.Category.Name,
			["STAGE"] = kind.DisplayName(),
			["ATTEMPT"] = card.Attempt.ToString(CultureInfo.InvariantCulture),
			["ATTEMPT_LIMIT"] = card.AttemptLimit.ToString(CultureInfo.InvariantCulture),
			["ROUND_SEQUENCE"] = sequence.ToString(CultureInfo.InvariantCulture),
			["CARD_DESCRIPTION"] = card.Description,
			["BRANCH"] = PipelineContract.BranchName(card.Id),
			["TARGET_BRANCH"] = targetBranch,
			["HISTORY"] = History(kind == RoundKind.Challenge ? WithoutReviews(history) : history),
		};

		CardRound? work = history.LastOrDefault(round => round is { Kind: RoundKind.Work, Outcome: RoundOutcome.Completed });
		CardRound? latestChange = history.LastOrDefault(round => round is { Kind: RoundKind.Work, Outcome: RoundOutcome.Completed } or { Kind: RoundKind.Resolve, Outcome: RoundOutcome.Resolved });

		bool resolved = latestChange?.Kind == RoundKind.Resolve;
		CardRound? gates = history.LastOrDefault(round => round is { Kind: RoundKind.Gate, Outcome: RoundOutcome.Passed or RoundOutcome.Skipped });

		if (kind == RoundKind.Review)
		{
			values["RESOLUTION"] = resolved ? Quote(latestChange) : InstructionPart.Empty;
			values["WORK_TO_REVIEW"] = resolved ? InstructionPart.Empty : Quote(work);
			values["CARD_WORK"] = resolved ? Quote(work, followingResolution: true) : InstructionPart.Empty;
			values["GATE_RESULTS"] = Quote(gates, resolved);
			values["PREVIOUS_FINDINGS"] = PreviousFindings(history, steps, resolved);
			return values;
		}

		CardRound? last = history.LastOrDefault();
		values["UNFINISHED_ATTEMPT"] = last?.Kind == kind && last.Outcome is RoundOutcome.Errored or RoundOutcome.Blocked or RoundOutcome.Interrupted ? Quote(last) : InstructionPart.Empty;
		if (kind == RoundKind.Challenge)
		{
			// The challenger judges the work for itself: nothing here comes from a review or a proof check but whether each earlier finding was upheld or dismissed.
			values["RESOLUTION"] = resolved ? Quote(latestChange) : InstructionPart.Empty;
			values["CARD_WORK"] = Quote(work, resolved);
			values["GATE_RESULTS"] = Quote(gates, resolved);
			values["PREVIOUS_CHALLENGES"] = PreviousChallenges(history, steps);
			values["CAN_DECLINE"] = card.Challenge == CardChallenge.ChallengersChoice ? "true" : string.Empty;
			values["MUST_CHALLENGE"] = card.Challenge == CardChallenge.Always ? "true" : string.Empty;
		}
		else if (kind == RoundKind.ProofCheck)
		{
			values["FINDING"] = Quote(history.LastOrDefault(round => round.Outcome == RoundOutcome.Challenged), maxLength: 30_000, headLength: 10_000);
		}
		else if (kind == RoundKind.Resolve)
		{
			values["CONFLICT"] = Quote(history.LastOrDefault(round => round is { Kind: RoundKind.Merge, Outcome: RoundOutcome.Conflicted }));
			values["CARD_WORK"] = Quote(work);
		}
		else
		{
			CardRound? setback = history.LastOrDefault(round => round.Outcome is RoundOutcome outcome && (outcome.IsSendBack() || SentBackUnruled(round, steps)));
			values["SETBACK"] = setback?.Outcome == RoundOutcome.Upheld ? UpheldFinding(setback, history, followingResolution: false) : Quote(setback);
			values["MERGE_CONFLICT"] = setback?.Kind == RoundKind.Merge && (latestChange is null || latestChange.Sequence < setback.Sequence) ? "true" : string.Empty;
		}

		return values;
	}

	// A proven finding nobody ruled on went to the worker as it was.
	private static bool SentBackUnruled(CardRound round, RoundStep[] steps)
	{
		return round.Outcome == RoundOutcome.Challenged && PipelineRules.FindingStandingOf(round.Sequence, steps) == FindingStanding.SentToWorker;
	}

	// The finding with its proof, then the ruling that upheld it: whoever fixes or checks the work needs both.
	private static InstructionValue UpheldFinding(CardRound ruling, List<CardRound> history, bool followingResolution)
	{
		CardRound? finding = history.LastOrDefault(round => round.Outcome == RoundOutcome.Challenged && round.Sequence < ruling.Sequence);

		return new InstructionValue(Quote(finding, followingResolution), Quote(ruling, followingResolution));
	}

	// What the next review must see fixed: the latest rejection and the latest finding of the challenger that sent the work back, oldest first.
	private static InstructionValue PreviousFindings(List<CardRound> history, RoundStep[] steps, bool resolved)
	{
		CardRound? rejection = history.LastOrDefault(round => round is { Kind: RoundKind.Review, Outcome: RoundOutcome.Rejected });
		CardRound? challenge = history.LastOrDefault(round => round.Outcome == RoundOutcome.Upheld || SentBackUnruled(round, steps));
		InstructionValue rejected = Quote(rejection, resolved);
		InstructionValue challenged = challenge?.Outcome == RoundOutcome.Upheld ? UpheldFinding(challenge, history, resolved) : Quote(challenge, resolved);

		return rejection?.Sequence > challenge?.Sequence ? new InstructionValue([.. challenged.Parts, .. rejected.Parts]) : new InstructionValue([.. rejected.Parts, .. challenged.Parts]);
	}

	// The challenger's own earlier findings, so it neither repeats a dismissed one nor misses that an upheld one is still there. Of the reviewer's part only the ruling itself is given, never its reasons.
	private static InstructionValue PreviousChallenges(List<CardRound> history, RoundStep[] steps)
	{
		const int maxFindings = 5;
		CardRound[] findings = [.. history.Where(round => round.Outcome is RoundOutcome.Challenged or RoundOutcome.Unproven)];

		return new InstructionValue(findings.TakeLast(maxFindings).Select(finding =>
		{
			InstructionPart quote = Quote(finding, maxLength: 6_000, headLength: 2_000);

			return quote with { Text = $"{StandingText(finding, steps)} {quote.Text}" };
		}));
	}

	private static string StandingText(CardRound finding, RoundStep[] steps)
	{
		if (finding.Outcome == RoundOutcome.Unproven)
		{
			return "Not proven:";
		}

		return PipelineRules.FindingStandingOf(finding.Sequence, steps) switch
		{
			FindingStanding.Upheld => "Upheld:",
			FindingStanding.Dismissed => "Dismissed:",
			FindingStanding.SentToWorker => "Sent to the worker:",
			_ => "Not checked yet:",
		};
	}

	private static List<CardRound> WithoutReviews(List<CardRound> history)
	{
		return [.. history.Where(round => !round.Kind.BelongsToReviewer())];
	}

	// Four reports compete for space after a resolution. Keep the resolution itself at the larger cap.
	private static InstructionPart Quote(CardRound? round, bool followingResolution)
	{
		return followingResolution ? Quote(round, maxLength: 10_000, headLength: 4_000) : Quote(round);
	}

	// A proven finding shares one quote's length with its proof. One recorded before proofs were stored on their own has the proof in its report and is quoted like any other round.
	private static InstructionPart Quote(CardRound? round, int maxLength = 15_000, int headLength = 5_000)
	{
		if (round is null)
		{
			return InstructionPart.Empty;
		}

		StringBuilder text = new(Describe(round));
		text.Append('.');
		if (!string.IsNullOrWhiteSpace(round.Note))
		{
			text.AppendLine().AppendLine().Append(round.Note);
		}

		if (!string.IsNullOrWhiteSpace(round.Report))
		{
			text.AppendLine().AppendLine().Append(round.Proof is null ? ReportText.Excerpt(round.Report, maxLength, headLength) : round.Report);
		}

		return round.Proof is null ? new InstructionPart(text.ToString()) : new InstructionPart(text.ToString(), round.Proof).Shorten(maxLength);
	}

	private static string History(List<CardRound> history)
	{
		const int maxHistoryLines = 20;
		const int maxNoteLength = 200;
		List<string> lines = [];
		int omitted = Math.Max(0, history.Count - maxHistoryLines);
		if (omitted > 0)
		{
			lines.Add(string.Create(CultureInfo.InvariantCulture, $"- ({omitted} earlier {(omitted == 1 ? "round" : "rounds")} omitted)"));
		}

		foreach (CardRound round in history.Skip(omitted))
		{
			string line = "- " + Describe(round);
			if (!string.IsNullOrWhiteSpace(round.Note))
			{
				string note = string.Join(' ', round.Note.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
				line += ": " + ReportText.Clip(note, maxNoteLength);
			}

			lines.Add(line);
		}

		return string.Join(Environment.NewLine, lines);
	}

	private static string Describe(CardRound round)
	{
		string agent = round.Agent is null ? string.Empty : $" by {round.Agent.Name}";
		return string.Create(CultureInfo.InvariantCulture, $"Round {round.Sequence}, attempt {round.Attempt}, {round.Kind.DisplayName()}, {round.Outcome.DisplayName()}{agent}");
	}
}
