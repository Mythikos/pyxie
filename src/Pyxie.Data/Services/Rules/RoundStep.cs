using Pyxie.Data.Entities;
using Pyxie.Data.Enums;

namespace Pyxie.Data.Services.Rules;

/// <summary>The part of a round that tells where the card went, so a rule about a card's history can be applied wherever its rounds were loaded, and to a round that is only about to open.</summary>
/// <param name="Sequence">The one-based position of the round in the card's history.</param>
/// <param name="Kind">The stage the round ran.</param>
/// <param name="Outcome">How the round ended, or <see langword="null"/> while it is running or about to open.</param>
public sealed record RoundStep(int Sequence, RoundKind Kind, RoundOutcome? Outcome)
{
	/// <summary>Takes the step from a stored round.</summary>
	/// <param name="round">The round.</param>
	/// <returns>The step.</returns>
	public static RoundStep From(CardRound round)
	{
		return new RoundStep(round.Sequence, round.Kind, round.Outcome);
	}
}
