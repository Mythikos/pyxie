using System.Text.Json.Serialization;

using Pyxie.Data.Transfer.Files.V1;

namespace Pyxie.Data.Transfer.Files.V7;

/// <summary>A version 7 settings file as it is written and read. It adds the challenger: a role on each agent and a third briefing. Frozen: a change to it is a new version. Every member is nullable so a missing one is reported by name instead of becoming a default; the members' JSON names are their own and never follow the C# names.</summary>
internal sealed record SettingsDocumentV7
{
	/// <summary>Gets the format marker, <see cref="SettingsFileFormat.Name"/>.</summary>
	[JsonPropertyName("format")]
	public string? Format { get; init; }

	/// <summary>Gets the file version, 7.</summary>
	[JsonPropertyName("version")]
	public int? Version { get; init; }

	/// <summary>Gets the agents, or <see langword="null"/> when the file does not hold them.</summary>
	[JsonPropertyName("agents")]
	public List<AgentEntryV7?>? Agents { get; init; }

	/// <summary>Gets the gates in the order they run, or <see langword="null"/> when the file does not hold them.</summary>
	[JsonPropertyName("gates")]
	public List<GateEntryV1?>? Gates { get; init; }

	/// <summary>Gets the categories, or <see langword="null"/> when the file does not hold them.</summary>
	[JsonPropertyName("categories")]
	public List<CategoryEntryV1?>? Categories { get; init; }

	/// <summary>Gets the sandbox settings, or <see langword="null"/> when the file does not hold them.</summary>
	[JsonPropertyName("sandbox")]
	public SandboxEntryV1? Sandbox { get; init; }

	/// <summary>Gets the instructions, or <see langword="null"/> when the file does not hold them.</summary>
	[JsonPropertyName("instructions")]
	public InstructionsEntryV7? Instructions { get; init; }
}
