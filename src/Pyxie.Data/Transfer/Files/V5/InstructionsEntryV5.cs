using System.Text.Json.Serialization;

namespace Pyxie.Data.Transfer.Files.V5;

/// <summary>The unexpanded work and review instruction text in a version five file.</summary>
internal sealed record InstructionsEntryV5
{
	[JsonPropertyName("worker")]
	public string? Worker { get; init; }

	[JsonPropertyName("reviewer")]
	public string? Reviewer { get; init; }
}
