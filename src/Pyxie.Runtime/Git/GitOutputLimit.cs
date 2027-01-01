namespace Pyxie.Runtime.Git;

/// <summary>How much of a git command's standard output Pyxie keeps, and whether it may lose some of it. Output that Pyxie parses must be whole: a list with names missing from the middle looks like a shorter list.</summary>
/// <param name="Length">The most characters kept, or bytes when <paramref name="IsExact"/>.</param>
/// <param name="MayBeCut"><see langword="true"/> for an excerpt people read, which then says where it was cut; <see langword="false"/> for output Pyxie parses, where more than this is a <see cref="GitException"/>.</param>
/// <param name="IsExact">Whether the output is kept byte for byte (<see cref="Processes.ProcessResult.ExactOutput"/>) instead of as lines of text, which paths and the contents of files need.</param>
internal readonly record struct GitOutputLimit(int Length, bool MayBeCut, bool IsExact = false)
{
	/// <summary>Limits output that Pyxie parses.</summary>
	/// <param name="length">The most characters Pyxie reads.</param>
	/// <returns>The limit.</returns>
	public static GitOutputLimit Parsed(int length)
	{
		return new GitOutputLimit(length, MayBeCut: false);
	}

	/// <summary>Limits output that Pyxie parses byte for byte.</summary>
	/// <param name="length">The most bytes Pyxie reads.</param>
	/// <returns>The limit.</returns>
	public static GitOutputLimit Exact(int length)
	{
		return new GitOutputLimit(length, MayBeCut: false, IsExact: true);
	}

	/// <summary>Limits output that is an excerpt for people, which keeps its beginning and end.</summary>
	/// <param name="length">The most characters of the excerpt, not counting the marker for what was cut.</param>
	/// <returns>The limit.</returns>
	public static GitOutputLimit Excerpt(int length)
	{
		return new GitOutputLimit(length, MayBeCut: true);
	}
}
