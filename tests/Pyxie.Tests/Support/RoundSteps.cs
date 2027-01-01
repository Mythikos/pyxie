using Pyxie.Data.Enums;

namespace Pyxie.Tests.Support;

/// <summary>Reads a card's history from one line of text, so a theory can list many histories and each reports under a readable name.</summary>
public static class RoundSteps
{
	/// <summary>Reads rounds written as <c>Kind:Outcome</c>, oldest first and separated by spaces, with <c>Open</c> for a running round, as in <c>Challenge:Challenged ProofCheck:Open</c>.</summary>
	/// <param name="history">The rounds.</param>
	/// <returns>Their kinds and outcomes, in order.</returns>
	public static IReadOnlyList<(RoundKind Kind, RoundOutcome? Outcome)> Parse(string history)
	{
		return [.. history.Split(' ').Select(round => round.Split(':')).Select(parts => (Enum.Parse<RoundKind>(parts[0]), parts[1] == PipelineRoundLog.Open ? (RoundOutcome?)null : Enum.Parse<RoundOutcome>(parts[1])))];
	}
}
