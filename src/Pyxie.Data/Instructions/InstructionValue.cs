namespace Pyxie.Data.Instructions;

/// <summary>What a token stands for in one briefing: one text, or several quoted rounds shown in order with a blank line between them. The parts stay apart until the briefing is written, so when it is too long each gives way on its own and none disappears because it stands in the middle.</summary>
internal sealed class InstructionValue
{
	/// <summary>Initializes a new instance of the <see cref="InstructionValue"/> class.</summary>
	/// <param name="parts">The texts in the order they are shown; empty ones are left out.</param>
	public InstructionValue(params IEnumerable<InstructionPart> parts)
	{
		Parts = [.. parts.Where(part => part.Length > 0)];
	}

	/// <summary>Gets what is written between two parts.</summary>
	public static string Separator { get; } = Environment.NewLine + Environment.NewLine;

	/// <summary>Gets the texts, none of them empty.</summary>
	public IReadOnlyList<InstructionPart> Parts { get; }

	/// <summary>Gets a value indicating whether there is nothing to show, which also hides the sections that depend on the token.</summary>
	public bool IsEmpty => Parts.Count == 0;

	/// <summary>Gets the length of everything between the parts, which is never shortened.</summary>
	public int SeparatorLength => Separator.Length * Math.Max(0, Parts.Count - 1);

	/// <summary>Makes a value of one text.</summary>
	/// <param name="text">The text.</param>
	public static implicit operator InstructionValue(string text) => new(new InstructionPart(text));

	/// <summary>Makes a value of one part.</summary>
	/// <param name="part">The part.</param>
	public static implicit operator InstructionValue(InstructionPart part) => new(part);
}
