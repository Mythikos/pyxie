using System.Text.Json.Serialization;

using Pyxie.Data.Transfer.Files.V3;

namespace Pyxie.Data.Transfer.Files.V5;

/// <summary>Version five carries the two authored briefings alongside the existing project settings. Version six has the same shape and adds a harness name.</summary>
internal sealed record SettingsDocumentV5 : SettingsDocumentV3
{
	[JsonPropertyName("instructions")]
	[JsonPropertyOrder(1)]
	public InstructionsEntryV5? Instructions { get; init; }
}
