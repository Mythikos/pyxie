using System.Globalization;

using Pyxie.Data.Enums;

namespace Pyxie.Data.Services.Pipeline;

/// <summary>Owns the workspace paths, branch identity, fixed launch message and result words used by Pyxie's pipeline.</summary>
public static class PipelineContract
{
	/// <summary>The folder in each card's workspace that holds Pyxie's files. It is excluded from git.</summary>
	public const string WorkspaceFolder = ".pyxie";

	/// <summary>The briefing file, relative to the workspace.</summary>
	public const string BriefingFile = ".pyxie/briefing.md";

	/// <summary>The result file the agent writes, relative to the workspace.</summary>
	public const string ResultFile = ".pyxie/result.json";

	/// <summary>The prefix of every card branch.</summary>
	public const string BranchPrefix = "pyxie/card-";

	/// <summary>The key of the git trailer that names the card in the merge commit Pyxie writes on the target branch, so what landed on a branch is read from structured data and not from the commit's subject.</summary>
	public const string CardTrailerKey = "Pyxie-Card";

	/// <summary>The fixed standard input that directs every harness to its briefing and result files.</summary>
	public const string Prompt = "Read .pyxie/briefing.md and carry out what it asks. Before you finish, write .pyxie/result.json exactly as it describes.";

	/// <summary>The word for a finished work round.</summary>
	public const string Completed = "completed";

	/// <summary>The word for approved work.</summary>
	public const string Approved = "approved";

	/// <summary>The word for rejected work.</summary>
	public const string Rejected = "rejected";

	/// <summary>The word for a merge whose conflicts were resolved.</summary>
	public const string Resolved = "resolved";

	/// <summary>The word for a challenge that found nothing wrong.</summary>
	public const string Held = "held";

	/// <summary>The word for a challenge that found something. It needs proof, in the result file's <see cref="ProofField"/>; without it the finding is unproven.</summary>
	public const string Challenged = "challenged";

	/// <summary>The word for a challenge the challenger chose not to take on, on a card that leaves it the choice.</summary>
	public const string Declined = "declined";

	/// <summary>The word for a finding whose proof is valid.</summary>
	public const string Upheld = "upheld";

	/// <summary>The word for a finding whose proof proves nothing.</summary>
	public const string Dismissed = "dismissed";

	/// <summary>The field of the result file, beside the note and the report, that holds the proof of a challenger's finding.</summary>
	public const string ProofField = "proof";

	/// <summary>The word for a round that broke but may succeed on another attempt.</summary>
	public const string Errored = "errored";

	/// <summary>The word for a round that cannot go on without a person.</summary>
	public const string Blocked = "blocked";

	// A finding and its proof share one report; these keep both, with the heading, within the limit of a round's report.
	private const int MaxFindingLength = 30_000;
	private const int FindingHeadLength = 10_000;
	private const int MaxProofLength = 60_000;
	private const int ProofHeadLength = 20_000;

	// Below this a finding and its proof cannot each keep a beginning, an end, and the marker between them.
	private const int MinSplitLength = 300;

	private const string ProofHeading = "## Proof\n\n";

	/// <summary>Gets the branch a card works on.</summary>
	/// <param name="cardId">The card identifier.</param>
	/// <returns>The branch name, such as <c>pyxie/card-12</c>.</returns>
	public static string BranchName(int cardId)
	{
		return string.Create(CultureInfo.InvariantCulture, $"{BranchPrefix}{cardId}");
	}

	/// <summary>Gets the trailer line that names a card in the merge commit that landed it. Git reads it as a trailer only as the last paragraph of the message, so it follows the subject after a blank line.</summary>
	/// <param name="cardId">The card identifier.</param>
	/// <returns>The line, such as <c>Pyxie-Card: 12</c>.</returns>
	public static string CardTrailer(int cardId)
	{
		return string.Create(CultureInfo.InvariantCulture, $"{CardTrailerKey}: {cardId}");
	}

	/// <summary>Reads the card a branch belongs to.</summary>
	/// <param name="branchName">A branch name without <c>refs/heads/</c>.</param>
	/// <param name="cardId">The card identifier when the branch is a card branch; otherwise 0.</param>
	/// <returns><see langword="true"/> when <paramref name="branchName"/> is exactly a card branch name.</returns>
	public static bool TryParseBranchName(string branchName, out int cardId)
	{
		cardId = 0;
		if (!branchName.StartsWith(BranchPrefix, StringComparison.Ordinal))
		{
			return false;
		}

		string number = branchName[BranchPrefix.Length..];
		if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) || parsed <= 0 || BranchName(parsed) != branchName)
		{
			return false;
		}

		cardId = parsed;

		return true;
	}

	/// <summary>Gets the words an agent may report for a round kind, in the order the briefing lists them.</summary>
	/// <param name="kind">The round kind.</param>
	/// <returns>The words, or none for rounds that run no agent.</returns>
	public static IReadOnlyList<string> OutcomeWords(RoundKind kind)
	{
		return kind switch
		{
			RoundKind.Work => [Completed, Errored, Blocked],
			RoundKind.Review => [Approved, Rejected, Errored, Blocked],
			RoundKind.Resolve => [Resolved, Errored, Blocked],
			RoundKind.Challenge => [Held, Challenged, Declined, Errored, Blocked],
			RoundKind.ProofCheck => [Upheld, Dismissed, Errored, Blocked],
			_ => [],
		};
	}

	/// <summary>Applies the proof that came with a challenger's finding: a finding without proof is unproven, and with proof its report ends with the proof, in a section of its own. Pyxie never judges the proof. The rest of the report gives way when both are too long, and a long proof keeps its beginning and end. Any other result is returned as it is.</summary>
	/// <param name="kind">The kind of the round the agent ran.</param>
	/// <param name="result">The result the agent reported.</param>
	/// <param name="report">The report from the result file, if any.</param>
	/// <param name="proof">The proof from the result file, if any.</param>
	/// <returns>The result and report to record.</returns>
	public static (RoundResult Result, string? Report) WithProof(RoundKind kind, RoundResult result, string? report, string? proof)
	{
		if (kind != RoundKind.Challenge || result != RoundResult.Failed)
		{
			return (result, report);
		}

		if (string.IsNullOrWhiteSpace(proof))
		{
			return (RoundResult.Unproven, report);
		}

		string section = ProofHeading + ReportText.Excerpt(proof.Trim(), MaxProofLength, ProofHeadLength);

		return (result, string.IsNullOrWhiteSpace(report) ? section : ReportText.Excerpt(report.Trim(), MaxFindingLength, FindingHeadLength) + "\n\n" + section);
	}

	/// <summary>Shortens the report of a proven finding, as <see cref="WithProof"/> wrote it, for a briefing, or a text that ends with one. The finding and its proof are shortened apart, each keeping its beginning and end, so a long finding cannot hide where the proof starts. The finding gets a third of the length and the proof the rest, and either may use what the other leaves.</summary>
	/// <param name="report">The report of the challenge round. One without a proof keeps its beginning and end.</param>
	/// <param name="maxLength">The most characters to keep.</param>
	/// <returns>The report, shortened when it is longer than <paramref name="maxLength"/>.</returns>
	internal static string ExcerptFinding(string report, int maxLength)
	{
		int start = report.StartsWith(ProofHeading, StringComparison.Ordinal) ? 0 : report.IndexOf("\n\n" + ProofHeading, StringComparison.Ordinal);
		if (report.Length <= maxLength || start <= 0 || maxLength < MinSplitLength)
		{
			return ReportText.Excerpt(report, maxLength, maxLength / 3);
		}

		int proofLength = report.Length - start;
		int findingLimit = Math.Max(maxLength / 3, maxLength - proofLength);
		int proofLimit = maxLength - Math.Min(start, findingLimit);

		return ReportText.Excerpt(report[..start], findingLimit, findingLimit / 3) + ReportText.Excerpt(report[start..], proofLimit, proofLimit / 3);
	}

	/// <summary>Reads the result an agent reported.</summary>
	/// <param name="kind">The kind of the round the agent ran.</param>
	/// <param name="word">The outcome word from the result file. Case and surrounding spaces are ignored.</param>
	/// <returns>The result, or <see langword="null"/> when the word is not one of <see cref="OutcomeWords"/> for the kind.</returns>
	public static RoundResult? ResultOf(RoundKind kind, string? word)
	{
		string normalized = word?.Trim() ?? string.Empty;
		string? match = OutcomeWords(kind).FirstOrDefault(candidate => string.Equals(candidate, normalized, StringComparison.OrdinalIgnoreCase));

		return match switch
		{
			Completed or Approved or Resolved or Held or Dismissed => RoundResult.Succeeded,
			Rejected or Challenged or Upheld => RoundResult.Failed,
			Declined => RoundResult.Declined,
			Errored => RoundResult.Errored,
			Blocked => RoundResult.Blocked,
			_ => null,
		};
	}
}
