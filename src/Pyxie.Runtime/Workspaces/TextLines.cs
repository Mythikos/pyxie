using System.Text;

using Pyxie.Runtime.Git;

namespace Pyxie.Runtime.Workspaces;

/// <summary>Reads the lines of a file in a repository the way git takes them when it merges.</summary>
internal static class TextLines
{
	// A file larger than this is not read.
	private const int MaxFileBytes = 8 * 1024 * 1024;

	// git takes a file for binary, and writes no markers into it, when there is a NUL this near its start. A file with one further on is merged as text.
	private const int BinaryCheckBytes = 8000;

	/// <summary>Reads a file's lines. Each byte becomes one character, so lines that differ only in bytes that are not text still differ. Lines that differ only in their line break are the same.</summary>
	/// <param name="objects">The repository's reader.</param>
	/// <param name="blob">The full hash of the file's content.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The lines without their line breaks, or <see langword="null"/> for a file that is binary or larger than 8 MiB.</returns>
	public static async Task<string[]?> ReadAsync(GitObjectReader objects, string blob, CancellationToken cancellationToken)
	{
		if (await objects.ReadBlobAsync(blob, MaxFileBytes, cancellationToken) is not ReadOnlyMemory<byte> content || content.Span[..Math.Min(content.Length, BinaryCheckBytes)].Contains((byte)0))
		{
			return null;
		}

		string[] lines = Encoding.Latin1.GetString(content.Span).Split('\n');
		for (int index = 0; index < lines.Length; index++)
		{
			lines[index] = lines[index].TrimEnd('\r');
		}

		return lines;
	}
}
