namespace Pyxie.Data.Instructions;

/// <summary>The project-authored Markdown for future work and review rounds.</summary>
/// <param name="Worker">The worker's Markdown template.</param>
/// <param name="Reviewer">The reviewer's Markdown template.</param>
public sealed record InstructionTemplates(string Worker, string Reviewer)
{
	/// <summary>Gets the complete editable templates that reproduce Pyxie's original briefings.</summary>
	public static InstructionTemplates Default { get; } = new(InstructionDefaults.Worker, InstructionDefaults.Reviewer);
}
