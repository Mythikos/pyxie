namespace Pyxie.Data.Enums;

/// <summary>Presentation and classification helpers for <see cref="RoundKind"/>.</summary>
public static class RoundKindExtensions
{
	/// <summary>Gets the name people see for a round kind in card history.</summary>
	/// <param name="kind">The round kind.</param>
	/// <returns>The display name.</returns>
	public static string DisplayName(this RoundKind kind)
	{
		return kind switch
		{
			RoundKind.Work => "Work",
			RoundKind.Gate => "Gates",
			RoundKind.Review => "Review",
			RoundKind.Merge => "Merge",
			RoundKind.Resolve => "Resolve",
			RoundKind.Challenge => "Challenge",
			RoundKind.ProofCheck => "Proof check",
			_ => kind.ToString(),
		};
	}

	/// <summary>Determines whether rounds of a kind run an agent, and so carry a briefing and a copy of the agent.</summary>
	/// <param name="kind">The round kind.</param>
	/// <returns><see langword="true"/> for every kind but gate and merge rounds.</returns>
	public static bool RunsAgent(this RoundKind kind)
	{
		return kind.ChangesWork() || kind.JudgesWork();
	}

	/// <summary>Determines whether rounds of a kind change the card's work with an agent, so an earlier approval no longer covers what the card would merge.</summary>
	/// <param name="kind">The round kind.</param>
	/// <returns><see langword="true"/> for work and resolve rounds.</returns>
	public static bool ChangesWork(this RoundKind kind)
	{
		return kind is RoundKind.Work or RoundKind.Resolve;
	}

	/// <summary>Determines whether rounds of a kind run an agent that judges the work as it stands, so whatever it changes is discarded and it runs on the target branch's version of the files that steer a harness.</summary>
	/// <param name="kind">The round kind.</param>
	/// <returns><see langword="true"/> for review, challenge, and proof check rounds.</returns>
	public static bool JudgesWork(this RoundKind kind)
	{
		return kind.BelongsToReviewer() || kind == RoundKind.Challenge;
	}

	/// <summary>Determines whether rounds of a kind are run by the card's reviewer. What they say and produce is kept from the challenger, which judges the work for itself.</summary>
	/// <param name="kind">The round kind.</param>
	/// <returns><see langword="true"/> for review and proof check rounds.</returns>
	public static bool BelongsToReviewer(this RoundKind kind)
	{
		return kind is RoundKind.Review or RoundKind.ProofCheck;
	}
}
