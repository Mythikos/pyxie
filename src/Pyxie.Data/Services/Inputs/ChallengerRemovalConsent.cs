using Pyxie.Data.Services.ReadModels;

namespace Pyxie.Data.Services.Inputs;

/// <summary>What the caller of an operation that can leave the project without a challenger knows about the cards that would change. Every such operation requires one, so no caller loses the challenger of cards by leaving something out.</summary>
public sealed class ChallengerRemovalConsent
{
	private readonly string? _revision;

	private ChallengerRemovalConsent(string? revision)
	{
		_revision = revision;
	}

	/// <summary>Gets the consent of a caller that asked nobody: losing the challenger is refused when it would change a card. Callers that do not mean to take the role away pass this one.</summary>
	public static ChallengerRemovalConsent NotConfirmed { get; } = new(null);

	/// <summary>Gets the consent of a caller that was told to take the role away whatever cards that changes.</summary>
	public static ChallengerRemovalConsent Unconditional { get; } = new(null);

	/// <summary>Creates the consent of a person who was shown what losing the challenger does: it is refused when the challenger or the cards that would change are no longer the same.</summary>
	/// <param name="revision">The <see cref="ChallengerRemoval.Revision"/> of what was shown.</param>
	/// <returns>The consent.</returns>
	public static ChallengerRemovalConsent Confirmed(string revision)
	{
		ArgumentNullException.ThrowIfNull(revision);

		return new ChallengerRemovalConsent(revision);
	}

	internal bool Covers(ChallengerRemoval removal)
	{
		if (ReferenceEquals(this, Unconditional))
		{
			return true;
		}

		return _revision is null ? removal.CardCount == 0 : _revision == removal.Revision;
	}
}
