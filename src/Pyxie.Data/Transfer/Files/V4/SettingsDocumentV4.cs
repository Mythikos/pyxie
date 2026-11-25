using System.Text.Json.Serialization;

using Pyxie.Data.Transfer.Files.V3;

namespace Pyxie.Data.Transfer.Files.V4;

/// <summary>Version four carries project instructions alongside the existing version three fields.</summary>
internal sealed record SettingsDocumentV4 : SettingsDocumentV3
{
	[JsonPropertyName("instructions")]
	[JsonPropertyOrder(1)]
	public InstructionsEntryV4? Instructions { get; init; }
}
