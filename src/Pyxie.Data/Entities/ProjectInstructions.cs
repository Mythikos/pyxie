using Pyxie.Data.Instructions;

namespace Pyxie.Data.Entities;

/// <summary>The project's instruction overrides. Each absent value uses its shipped default.</summary>
public class ProjectInstructions
{
	internal const int SingletonId = 1;

	/// <summary>Gets the singleton row identifier.</summary>
	public int Id { get; private set; } = SingletonId;

	/// <summary>Gets or sets the saved worker briefing.</summary>
	public string? Worker { get; set; }

	/// <summary>Gets or sets the saved reviewer briefing.</summary>
	public string? Reviewer { get; set; }

	/// <summary>Gets or sets the saved challenger briefing. It stays absent, and the built-in text is used, in a project whose instructions were saved before there were challengers.</summary>
	public string? Challenger { get; set; }

	/// <summary>Gets or sets the version checked when replacing these instructions.</summary>
	public int Version { get; set; }

	internal InstructionSettings Effective() => new(new InstructionTemplates(Worker ?? InstructionTemplates.Default.Worker, Reviewer ?? InstructionTemplates.Default.Reviewer, Challenger ?? InstructionTemplates.Default.Challenger), Version);
}
