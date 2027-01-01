using System.Text;

namespace Pyxie.Runtime.Git;

/// <summary>A path in a repository, or one name of it, as git has it: bytes, with forward slashes between folders. git allows every byte but NUL in a path, so two paths can differ only in bytes that are not text, or in the kind of line break, and are still two files. Two values are equal when their bytes are.</summary>
public readonly struct GitPath : IEquatable<GitPath>, IComparable<GitPath>
{
	private readonly byte[]? _bytes;

	/// <summary>Initializes a new instance of the <see cref="GitPath"/> struct.</summary>
	/// <param name="bytes">The path as git printed it, which is copied.</param>
	public GitPath(ReadOnlySpan<byte> bytes)
	{
		_bytes = bytes.ToArray();
	}

	/// <summary>Gets the path's bytes, to hand back to git.</summary>
	public ReadOnlyMemory<byte> Bytes => _bytes;

	/// <summary>Gets the path as text, with its line breaks as they are. Bytes that are not UTF-8 are replaced, so two paths can have the same text; <see cref="ToString"/> tells them apart.</summary>
	public string Text => Encoding.UTF8.GetString(Bytes.Span);

	/// <summary>Determines whether two paths are the same.</summary>
	/// <param name="left">A path.</param>
	/// <param name="right">Another path.</param>
	/// <returns><see langword="true"/> when their bytes are equal.</returns>
	public static bool operator ==(GitPath left, GitPath right)
	{
		return left.Equals(right);
	}

	/// <summary>Determines whether two paths differ.</summary>
	/// <param name="left">A path.</param>
	/// <param name="right">Another path.</param>
	/// <returns><see langword="true"/> when their bytes are not equal.</returns>
	public static bool operator !=(GitPath left, GitPath right)
	{
		return !left.Equals(right);
	}

	/// <summary>Makes a path from text.</summary>
	/// <param name="text">The path, with forward slashes.</param>
	/// <returns>The path, in UTF-8.</returns>
	public static GitPath FromText(string text)
	{
		return new GitPath(Encoding.UTF8.GetBytes(text));
	}

	/// <summary>Makes the path of something in the folder this path is of.</summary>
	/// <param name="name">Its name, or its path from there.</param>
	/// <returns>The path, which is the name itself when this path is empty, because that is the repository root.</returns>
	public GitPath Append(GitPath name)
	{
		return Bytes.IsEmpty ? name : new GitPath([.. Bytes.Span, (byte)'/', .. name.Bytes.Span]);
	}

	/// <summary>Splits the path at its slashes.</summary>
	/// <returns>The folders on the way, from the repository root, and the last name.</returns>
	public IReadOnlyList<GitPath> Split()
	{
		ReadOnlySpan<byte> bytes = Bytes.Span;
		List<GitPath> names = [];
		foreach (Range name in bytes.Split((byte)'/'))
		{
			names.Add(new GitPath(bytes[name]));
		}

		return names;
	}

	/// <inheritdoc/>
	public bool Equals(GitPath other)
	{
		return Bytes.Span.SequenceEqual(other.Bytes.Span);
	}

	/// <inheritdoc/>
	public override bool Equals(object? obj)
	{
		return obj is GitPath other && Equals(other);
	}

	/// <inheritdoc/>
	public override int GetHashCode()
	{
		HashCode hash = default;
		hash.AddBytes(Bytes.Span);

		return hash.ToHashCode();
	}

	/// <summary>Compares two paths by their bytes, which is the order git lists them in.</summary>
	/// <param name="other">The other path.</param>
	/// <returns>Less than zero, zero, or more than zero when this path comes before, is the same as, or comes after the other.</returns>
	public int CompareTo(GitPath other)
	{
		return Bytes.Span.SequenceCompareTo(other.Bytes.Span);
	}

	/// <summary>Gets the path for people and agents to read: the text of it, or, when that would hide something, between double quotes with C escapes, as git writes such a path (<c>"p\rone"</c>, <c>"not\377utf8"</c>). It is always one line, and two different paths never read the same.</summary>
	/// <returns>The path.</returns>
	public override string ToString()
	{
		return GitText.IsPlain(Bytes.Span) ? Text : $"\"{GitText.Escape(Bytes.Span, quoted: true)}\"";
	}
}
