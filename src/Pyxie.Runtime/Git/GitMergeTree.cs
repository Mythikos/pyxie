namespace Pyxie.Runtime.Git;

/// <summary>The outcome of merging two commits without a working tree (see <see cref="GitClient.MergeTreeAsync"/>).</summary>
/// <param name="Tree">The merged tree. With conflicts it holds conflict markers and must not be committed.</param>
/// <param name="IsClean">Whether git merged everything. A merge can conflict without a single conflicted file: when one side splits a folder in two and the other adds a file to it, git cannot tell where the file belongs.</param>
/// <param name="Conflicts">The paths that conflict, in git's order, each once.</param>
/// <param name="Messages">What git said about the merge; empty for a clean one.</param>
public sealed record GitMergeTree(string Tree, bool IsClean, IReadOnlyList<GitConflict> Conflicts, IReadOnlyList<GitMergeMessage> Messages)
{
	/// <summary>Gets the conflicts that none of the <see cref="Conflicts"/> shows.</summary>
	/// <returns>What git says about each.</returns>
	public IReadOnlyList<string> ConflictsInNoFile()
	{
		HashSet<GitPath> files = [.. Conflicts.Select(conflict => conflict.Path)];

		return [.. Messages.Where(message => message.IsConflict && !message.Paths.Any(files.Contains)).Select(message => message.Text)];
	}

	/// <summary>Gets the paths a conflicted file goes by: its own, and those git names beside it in a conflict, such as what each side renamed it to.</summary>
	/// <param name="path">The conflicted file.</param>
	/// <returns>The paths.</returns>
	public IReadOnlySet<GitPath> NamesOf(GitPath path)
	{
		return Messages.Where(message => message.IsConflict && message.Paths.Contains(path)).SelectMany(message => message.Paths).Append(path).ToHashSet();
	}
}
