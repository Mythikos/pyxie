namespace Pyxie.Data.Entities;

/// <summary>A record, made when a round opens, of one file chosen for it. Only whether the file could be supplied is added later, once, when the files are handed in. What the limit left out is only counted, on the round.</summary>
public sealed class RoundMediaInput
{
	/// <summary>Gets or sets the receiving round.</summary>
	public int RoundId { get; set; }
	/// <summary>Gets or sets the file.</summary>
	public Guid MediaFileId { get; set; }
	/// <summary>Gets or sets the file's metadata.</summary>
	public MediaFile File { get; set; } = new();
	/// <summary>Gets or sets a value indicating whether the round ran without the file, because its stored bytes were missing or changed. People are shown it in the card's history. No briefing mentions it, because a challenger must not learn from a work round that the reviewer produced files.</summary>
	public bool IsUnavailable { get; set; }
}
