namespace Pyxie.Data.Enums;

/// <summary>Whether the project's challenger tries to break a card's approved work before Pyxie merges it. Decided when the card is created and kept until a person edits it or the project loses its challenger.</summary>
public enum CardChallenge
{
	/// <summary>The card is not challenged: the stage is recorded as skipped.</summary>
	Never = 0,

	/// <summary>The challenger decides whether the work is worth challenging, and says why when it declines.</summary>
	ChallengersChoice = 1,

	/// <summary>The challenger must challenge the work.</summary>
	Always = 2,
}
