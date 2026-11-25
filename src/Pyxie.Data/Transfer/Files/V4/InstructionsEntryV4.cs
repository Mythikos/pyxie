using System.Text.Json.Serialization;

namespace Pyxie.Data.Transfer.Files.V4;

/// <summary>The four authored instruction fields in version four. Null fields are reported by name.</summary>
internal sealed record InstructionsEntryV4
{
	[JsonPropertyName("worker")]
	public string? Worker { get; init; }

	[JsonPropertyName("reviewer")]
	public string? Reviewer { get; init; }

	[JsonPropertyName("workerLaunch")]
	public string? WorkerLaunch { get; init; }

	[JsonPropertyName("reviewerLaunch")]
	public string? ReviewerLaunch { get; init; }
}
