namespace Pyxie.Runtime.Media;

/// <summary>What a round is told about the files handed to it, in the shape agents publish with (<see cref="MediaManifest"/>) and the files it did not get. Paths are relative to its media folder.</summary>
public sealed record MediaInputManifest
{
	/// <summary>Gets the exchange version.</summary>
	public int Version { get; init; } = 1;
	/// <summary>Gets the supplied files. Every one of them is in the folder, complete and verified.</summary>
	public IReadOnlyList<MediaManifestEntry> Files { get; init; } = [];
	/// <summary>Gets the files that were chosen for the round and are not in the folder.</summary>
	public IReadOnlyList<MediaNotSupplied> NotSupplied { get; init; } = [];
	/// <summary>Gets how much older evidence was not chosen for the round, or <see langword="null"/> when nothing was left out.</summary>
	public MediaOmittedEvidence? OmittedEvidence { get; init; }
}
