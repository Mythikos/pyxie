using System.Text.Json.Serialization;

using Pyxie.Data.Transfer.Files.V3;

namespace Pyxie.Data.Transfer.Files.V7;

/// <summary>An agent in a version 7 settings file: a version 3 agent that also says whether it is the challenger.</summary>
internal sealed record AgentEntryV7 : AgentEntryV3
{
	/// <summary>Gets whether the agent is the project's challenger. Written after the roles the base entry holds.</summary>
	[JsonPropertyName("canChallenge")]
	[JsonPropertyOrder(1)]
	public bool? CanChallenge { get; init; }
}
