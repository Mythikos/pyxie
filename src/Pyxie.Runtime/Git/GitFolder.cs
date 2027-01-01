namespace Pyxie.Runtime.Git;

/// <summary>A folder of a commit, with the folders above it, so that a link that leads up (<c>..</c>) finds the folder that is really there.</summary>
/// <param name="Tree">The full hash of the folder's tree, or of the commit for its root.</param>
/// <param name="Path">The folder's path in the commit; empty for the root.</param>
/// <param name="Parent">The folder above, or <see langword="null"/> for the root.</param>
public sealed record GitFolder(string Tree, GitPath Path, GitFolder? Parent)
{
	/// <summary>Gets the root folder of a commit.</summary>
	/// <param name="commit">The full hash of the commit.</param>
	/// <returns>The folder.</returns>
	public static GitFolder RootOf(string commit)
	{
		return new GitFolder(commit, default, Parent: null);
	}

	/// <summary>Gets a folder in this one.</summary>
	/// <param name="name">Its name.</param>
	/// <param name="tree">The full hash of its tree.</param>
	/// <returns>The folder.</returns>
	public GitFolder Enter(GitPath name, string tree)
	{
		return new GitFolder(tree, Path.Append(name), this);
	}
}
