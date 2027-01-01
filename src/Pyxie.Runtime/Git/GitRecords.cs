using System.Text;

namespace Pyxie.Runtime.Git;

/// <summary>Takes apart what git prints for programs (<c>-z</c>): fields that each end with a NUL, which is the one byte a path never holds. Output that is not in the expected form is a <see cref="GitException"/>, never a shorter list.</summary>
internal static class GitRecords
{
	/// <summary>Splits output at its NULs.</summary>
	/// <param name="output">The output.</param>
	/// <returns>The fields, without what follows the last NUL, which is nothing.</returns>
	public static IReadOnlyList<ReadOnlyMemory<byte>> Split(ReadOnlyMemory<byte> output)
	{
		List<ReadOnlyMemory<byte>> fields = [];
		ReadOnlyMemory<byte> rest = output;
		for (int end = rest.Span.IndexOf((byte)0); end >= 0; end = rest.Span.IndexOf((byte)0))
		{
			fields.Add(rest[..end]);
			rest = rest[(end + 1)..];
		}

		return rest.IsEmpty ? fields : throw Unreadable();
	}

	/// <summary>Takes apart an entry: words separated by spaces, a tab, and a path.</summary>
	/// <param name="entry">The entry.</param>
	/// <param name="words">How many words there are.</param>
	/// <returns>The words and the path.</returns>
	public static (string[] Words, GitPath Path) ParseEntry(ReadOnlyMemory<byte> entry, int words)
	{
		int tab = entry.Span.IndexOf((byte)'\t');
		string[] parsed = tab < 0 ? [] : Text(entry[..tab]).Split(' ', StringSplitOptions.RemoveEmptyEntries);

		return parsed.Length == words ? (parsed, new GitPath(entry.Span[(tab + 1)..])) : throw Unreadable();
	}

	/// <summary>Reads a field that git writes itself, such as a hash or a number.</summary>
	/// <param name="field">The field.</param>
	/// <returns>Its text.</returns>
	public static string Text(ReadOnlyMemory<byte> field)
	{
		return Encoding.UTF8.GetString(field.Span);
	}

	/// <summary>Makes the failure for output that is not in the expected form.</summary>
	/// <returns>The exception.</returns>
	public static GitException Unreadable()
	{
		return new GitException("git printed something Pyxie cannot read.");
	}
}
