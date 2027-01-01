using Pyxie.Data.Services.Pipeline;

namespace Pyxie.Data.Instructions;

/// <summary>One quoted text of a briefing: a plain text, or a challenger's finding with its proof. A finding and its proof share one quote's length but are shortened apart, and they are joined only when the briefing is written, so nothing either of them says can be mistaken for where the other starts.</summary>
/// <param name="Text">The text, or the finding.</param>
/// <param name="Proof">The proof of the finding, or an empty string for a plain text.</param>
internal sealed record InstructionPart(string Text, string Proof = "")
{
	// Below this a finding and its proof cannot each keep a beginning, an end, and the marker between them.
	private const int MinSplitLength = 300;

	/// <summary>Gets a part with nothing in it.</summary>
	public static InstructionPart Empty { get; } = new(string.Empty);

	/// <summary>Gets the length of the part as <see cref="ToString"/> writes it.</summary>
	public int Length => Proof.Length == 0 ? Text.Length : Text.Length + ProofHeading.Length + Proof.Length;

	private static string ProofHeading { get; } = InstructionValue.Separator + "## Proof" + InstructionValue.Separator;

	/// <summary>Shortens the part, keeping its beginning and end, and those of the finding and the proof each when it has both (see <see cref="ReportText.ExcerptProven"/>).</summary>
	/// <param name="maxLength">The longest the part may be, at least 100.</param>
	/// <returns>This part when it fits; otherwise a shorter one.</returns>
	public InstructionPart Shorten(int maxLength)
	{
		if (Length <= maxLength)
		{
			return this;
		}

		int shared = maxLength - ProofHeading.Length;
		if (Proof.Length == 0 || shared < MinSplitLength)
		{
			return new InstructionPart(ReportText.Excerpt(ToString(), maxLength, maxLength / 3));
		}

		(string finding, string proof) = ReportText.ExcerptProven(Text, Proof, shared);

		return new InstructionPart(finding, proof);
	}

	/// <summary>Writes the part, with the proof under a heading of its own.</summary>
	/// <returns>The Markdown.</returns>
	public override string ToString()
	{
		return Proof.Length == 0 ? Text : Text + ProofHeading + Proof;
	}
}
