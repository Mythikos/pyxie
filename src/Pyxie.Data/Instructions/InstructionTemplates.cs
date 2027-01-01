namespace Pyxie.Data.Instructions;

/// <summary>The project-authored Markdown for future work, review, and challenge rounds.</summary>
/// <param name="Worker">The worker's Markdown template.</param>
/// <param name="Reviewer">The reviewer's Markdown template.</param>
/// <param name="Challenger">The challenger's Markdown template.</param>
public sealed record InstructionTemplates(string Worker, string Reviewer, string Challenger)
{
	/// <summary>Gets the complete editable templates that Pyxie ships.</summary>
	public static InstructionTemplates Default { get; } = new(InstructionDefaults.Worker, InstructionDefaults.Reviewer, InstructionDefaults.Challenger);
}
