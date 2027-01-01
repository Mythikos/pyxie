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

	/// <summary>The field of the result file that holds the outcome word.</summary>
	public const string OutcomeField = "outcome";

	/// <summary>The field of the result file that holds the one line for the card's history.</summary>
	public const string NoteField = "note";

	/// <summary>The field of the result file that holds the details.</summary>
	public const string ReportField = "report";

	/// <summary>The field of the result file, beside the note and the report, that holds the proof of a challenger's finding.</summary>
	public const string ProofField = "proof";

	/// <summary>The word for a round that broke but may succeed on another attempt.</summary>
	public const string Errored = "errored";

	/// <summary>The word for a round that cannot go on without a person.</summary>
	public const string Blocked = "blocked";

	/// <summary>Gets the fields of the result file that Pyxie reads, without regard to case. A file may have others, which mean nothing.</summary>
	public static IReadOnlyList<string> ResultFields { get; } = Array.AsReadOnly([OutcomeField, NoteField, ReportField, ProofField]);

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

	/// <summary>Decides what a result comes to given the proof that came with it: a challenger's finding without proof is unproven. Only a finding has a proof, so any other result is returned without one. Pyxie never judges the proof.</summary>
	/// <param name="kind">The kind of the round the agent ran.</param>
	/// <param name="result">The result the agent reported.</param>
	/// <param name="proof">The proof, if any. Blank text is none.</param>
	/// <returns>The result to record, and the proof without surrounding space when the result is a proven finding.</returns>
	public static (RoundResult Result, string? Proof) WithProof(RoundKind kind, RoundResult result, string? proof)
	{
		if (kind != RoundKind.Challenge || result != RoundResult.Failed)
		{
			return (result, null);
		}

		return string.IsNullOrWhiteSpace(proof) ? (RoundResult.Unproven, null) : (result, proof.Trim());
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
