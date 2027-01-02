using System.Globalization;

using Pyxie.Runtime.Git;

namespace Pyxie.Runtime.Workspaces;

/// <summary>A conflict marker that was left in a file.</summary>
/// <param name="Path">The file.</param>
/// <param name="Line">The line, counted from 1.</param>
internal readonly record struct LeftMarker(GitPath Path, int Line)
{
	/// <inheritdoc/>
	public override string ToString()
	{
		return string.Create(CultureInfo.InvariantCulture, $"{Path}:{Line}");
	}
}
