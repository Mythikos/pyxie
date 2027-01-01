using System.Text.Json.Serialization;

namespace Pyxie.Data.Transfer.Files.V7;

/// <summary>The unexpanded work, review, and challenge instruction text in a version 7 file.</summary>
internal sealed record InstructionsEntryV7
{
	/// <summary>Gets the worker briefing.</summary>
	[JsonPropertyName("worker")]
	public string? Worker { get; init; }

	/// <summary>Gets the reviewer briefing.</summary>
	[JsonPropertyName("reviewer")]
	public string? Reviewer { get; init; }

	/// <summary>Gets the challenger briefing.</summary>
	[JsonPropertyName("challenger")]
	public string? Challenger { get; init; }
}
