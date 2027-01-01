namespace Pyxie.Runtime.Media;

/// <summary>What an agent publishes with its round. Paths are relative to its media folder. <see cref="MediaInputManifest"/> is what a round is handed.</summary>
public sealed record MediaManifest
{
	/// <summary>Gets the exchange version.</summary>
	public int Version { get; init; } = 1;
	/// <summary>Gets the explicitly published files.</summary>
	public IReadOnlyList<MediaManifestEntry> Files { get; init; } = [];
}
