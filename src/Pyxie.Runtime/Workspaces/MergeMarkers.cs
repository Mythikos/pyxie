using Pyxie.Runtime.Git;

namespace Pyxie.Runtime.Workspaces;

/// <summary>The markers of one merge. Pyxie starts the merge whose conflicts an agent resolves, so it also says how long git's markers are, and it takes a length that no line the merge could confuse them with has. Then a marker that is left behind is known by its length alone: no example in a guide to git and no underline of a heading looks like it. Both the start of the merge and the check of its resolution work this out from the same two commits.</summary>
/// <param name="Length">How many signs git's markers have. Where two files came to one name, git adds one sign, so that length is free as well.</param>
/// <param name="LinesBefore">The lines either side has, in any file, with a run of seven or more signs that open, divide, or close a side, as <see cref="TextLines"/> reads them.</param>
internal sealed record MergeMarkers(int Length, IReadOnlySet<string> LinesBefore)
{
	private static readonly string[] s_signs = [.. "<|>".Select(sign => new string(sign, ConflictMarkers.Length))];

	/// <summary>Chooses the markers of a merge.</summary>
	/// <param name="git">The git client.</param>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="merge">git's own merge of the two commits.</param>
	/// <param name="ours">The full hash of the first.</param>
	/// <param name="theirs">The full hash of the second.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The markers.</returns>
	/// <exception cref="GitException">The repository could not be read.</exception>
	public static async Task<MergeMarkers> ChooseAsync(GitClient git, string directory, GitMergeTree merge, string ours, string theirs, CancellationToken cancellationToken)
	{
		// Lines with a run of these signs are rare, so none in the whole repository may look like a marker. An underline of any length is common, and only those in the files that conflict can be mistaken for one.
		IReadOnlySet<string> before = await git.FindLinesWithAsync(directory, [ours, theirs], s_signs, cancellationToken);
		HashSet<int> taken = [.. before.Select(ConflictMarkers.LengthOf)];
		await using GitObjectReader objects = git.OpenObjects(directory);
		foreach (string version in await ListVersionsAsync(new GitTrees(objects), merge, [ours, theirs], cancellationToken))
		{
			if (await TextLines.ReadAsync(objects, version, cancellationToken) is string[] lines)
			{
				taken.UnionWith(lines.Select(ConflictMarkers.LengthOf));
			}
		}

		int length = ConflictMarkers.Length;
		while (taken.Contains(length) || taken.Contains(length + 1))
		{
			length++;
		}

		return new MergeMarkers(length, before);
	}

	// What each side has of the files that conflict, at every name git gives them, and the contents the merge compared, which are the only trace of a file that one side moved and the other changed where it was.
	private static async Task<IReadOnlySet<string>> ListVersionsAsync(GitTrees trees, GitMergeTree merge, IReadOnlyList<string> sides, CancellationToken cancellationToken)
	{
		HashSet<string> versions = [];
		foreach (GitPath name in merge.Conflicts.SelectMany(conflict => merge.NamesOf(conflict.Path)).ToHashSet())
		{
			foreach (string side in sides)
			{
				if (await trees.FindAsync(side, name, cancellationToken) is { IsFile: true } version)
				{
					versions.Add(version.Id);
				}
			}
		}

		versions.UnionWith(merge.Conflicts.SelectMany(conflict => new[] { conflict.Ours, conflict.Theirs }).OfType<GitObject>().Where(compared => compared.IsFile).Select(compared => compared.Id));

		return versions;
	}
}
