namespace Pyxie.Runtime.Media;

/// <summary>A file chosen for a round that it was not given, and why.</summary>
/// <param name="Name">The display filename.</param>
/// <param name="Caption">The optional plain-text caption.</param>
/// <param name="Source">The round that produced the file, described as in <see cref="MediaManifestEntry.Source"/>.</param>
/// <param name="Reason">Why, such as <see cref="Unavailable"/>.</param>
public sealed record MediaNotSupplied(string Name, string? Caption, string Source, string Reason)
{
	/// <summary>The reason of a file whose stored bytes are missing or changed.</summary>
	public const string Unavailable = "unavailable";
}
