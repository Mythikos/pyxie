using System.Globalization;
using System.Text;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services.Pipeline;

namespace Pyxie.Data.Instructions;

/// <summary>Selects the card facts and recorded round evidence available to a role. All instruction prose and optional section headings live in the templates.</summary>
internal static class InstructionContext
{
	internal static Dictionary<string, string> Create(WorkCard card, RoundKind kind, int sequence, IReadOnlyCollection<CardRound> previous, string targetBranch)
	{
		List<CardRound> history = [.. previous.OrderBy(round => round.Sequence)];
		Dictionary<string, string> values = new(StringComparer.Ordinal)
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
			["HISTORY"] = History(history),
		};

		CardRound? work = history.LastOrDefault(round => round is { Kind: RoundKind.Work, Outcome: RoundOutcome.Completed });
		CardRound? latestChange = history.LastOrDefault(round => round is { Kind: RoundKind.Work, Outcome: RoundOutcome.Completed } or { Kind: RoundKind.Resolve, Outcome: RoundOutcome.Resolved });

		if (kind == RoundKind.Review)
		{
			bool resolved = latestChange?.Kind == RoundKind.Resolve;
			values["RESOLUTION"] = resolved ? Quote(latestChange) : string.Empty;
			values["WORK_TO_REVIEW"] = resolved ? string.Empty : Quote(work);
			values["CARD_WORK"] = resolved ? Quote(work, followingResolution: true) : string.Empty;
			values["GATE_RESULTS"] = Quote(history.LastOrDefault(round => round is { Kind: RoundKind.Gate, Outcome: RoundOutcome.Passed or RoundOutcome.Skipped }), resolved);
			values["PREVIOUS_FINDINGS"] = Quote(history.LastOrDefault(round => round is { Kind: RoundKind.Review, Outcome: RoundOutcome.Rejected }), resolved);
			return values;
		}

		CardRound? last = history.LastOrDefault();
		values["UNFINISHED_ATTEMPT"] = last?.Kind == kind && last.Outcome is RoundOutcome.Errored or RoundOutcome.Blocked or RoundOutcome.Interrupted ? Quote(last) : string.Empty;
		if (kind == RoundKind.Resolve)
		{
			values["CONFLICT"] = Quote(history.LastOrDefault(round => round is { Kind: RoundKind.Merge, Outcome: RoundOutcome.Conflicted }));
			values["CARD_WORK"] = Quote(work);
		}
		else
		{
			CardRound? setback = history.LastOrDefault(round => round.Outcome is RoundOutcome outcome && outcome.IsSendBack());
			values["SETBACK"] = Quote(setback);
			values["MERGE_CONFLICT"] = setback?.Kind == RoundKind.Merge && (latestChange is null || latestChange.Sequence < setback.Sequence) ? "true" : string.Empty;
		}

		return values;
	}

	private static string Quote(CardRound? round, bool followingResolution = false)
	{
		if (round is null)
		{
			return string.Empty;
		}

		StringBuilder text = new(Describe(round));
		text.Append('.');
		if (!string.IsNullOrWhiteSpace(round.Note))
		{
			text.AppendLine().AppendLine().Append(round.Note);
		}

		if (!string.IsNullOrWhiteSpace(round.Report))
		{
			// Four reports compete for space after a resolution. Keep the resolution itself at the larger cap.
			text.AppendLine().AppendLine().Append(ReportText.Excerpt(round.Report, followingResolution ? 10_000 : 15_000, followingResolution ? 4_000 : 5_000));
		}

		return text.ToString();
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
