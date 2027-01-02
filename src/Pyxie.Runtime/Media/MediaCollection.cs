using System.Text.Json.Serialization;

using Pyxie.Data.Entities;

namespace Pyxie.Runtime.Media;

/// <summary>A round's durable media and what went wrong with its media, independent of the agent's work verdict.</summary>
/// <param name="Files">Files copied into the project's private object store.</param>
/// <param name="Problems">Lines for the round's report: which files it was not given at hand-in, and why publications could not be attached.</param>
/// <param name="Complete">Whether the manifest was fully examined.</param>
public sealed record MediaCollection(IReadOnlyList<MediaFile> Files, IReadOnlyList<string> Problems, bool Complete = false)
{
	/// <summary>An empty hand-out.</summary>
	public static readonly MediaCollection Empty = new([], []);

	/// <summary>Gets how many entries of the agent's manifest were examined, from its start. A collection that was cut off goes on after them, so an entry that failed is not reported twice. Null when that is not known, because 1.0.0 wrote the receipt without it: a collection then goes over the manifest from its start and passes over the files the receipt has.</summary>
	public int? Examined { get; init; } = 0;

	/// <summary>Gets whether this was read from a receipt whose seal vouches for it, so that what it says can be taken without comparing it with anything.</summary>
	[JsonIgnore]
	public bool IsSealed { get; init; }
}
