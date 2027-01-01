using Pyxie.Data.Services.ReadModels;

namespace Pyxie.Web.Components.Board;

/// <summary>Words the summary line above a card's history.</summary>
public static class HistorySummaryText
{
	/// <summary>Gets the summary line of a card's history.</summary>
	/// <param name="summary">What the card's rounds add up to.</param>
	/// <returns>The round counts and the send-backs, followed by <c>running</c> while a round is in progress. Challenge, proof check, and resolve rounds are counted only on a card that had one, since many cards never do.</returns>
	public static string Of(CardHistorySummary summary)
	{
		string counts = $"{summary.WorkRounds} work, {summary.GateRounds} gate, {summary.ReviewRounds} review{IfAny(summary.ChallengeRounds, "challenge")}{IfAny(summary.ProofCheckRounds, "proof check")}{IfAny(summary.ResolveRounds, "resolve")}, {summary.SendBacks} sent back";

		return summary.IsRunning ? $"{counts}, running" : counts;
	}

	private static string IfAny(int rounds, string kind)
	{
		return rounds > 0 ? $", {rounds} {kind}" : string.Empty;
	}
}
