namespace Pyxie.Data.Enums;

/// <summary>Presentation helpers for <see cref="CardChallenge"/>.</summary>
public static class CardChallengeExtensions
{
	/// <summary>Gets the name people see for a card's challenge setting.</summary>
	/// <param name="challenge">The setting.</param>
	/// <returns>The display name.</returns>
	public static string DisplayName(this CardChallenge challenge)
	{
		return challenge switch
		{
			CardChallenge.Never => "Never",
			CardChallenge.ChallengersChoice => "Challenger's choice",
			CardChallenge.Always => "Always",
			_ => challenge.ToString(),
		};
	}
}
