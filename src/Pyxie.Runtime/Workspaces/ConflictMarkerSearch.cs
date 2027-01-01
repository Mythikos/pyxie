using System.Text;

using Pyxie.Runtime.Git;

namespace Pyxie.Runtime.Workspaces;

/// <summary>Searches a merge commit for conflict markers that whoever resolved it left behind. Which files conflicted, what each side had, and what the merge commit has are all read from the repository by git's own bytes and hashes, so there is no name it cannot search.</summary>
internal sealed class ConflictMarkerSearch
{
	// A file larger than this is not searched.
	private const int MaxFileBytes = 8 * 1024 * 1024;

	// git takes a file for binary, and writes no markers into it, when there is a NUL this near its start. A file with one further on is merged as text.
	private const int BinaryCheckBytes = 8000;

	// A line that is a marker in a file that conflicted and the underline of a heading in any other.
	private const string HeadingUnderline = "=======";

	private readonly GitClient _git;
	private readonly string _directory;
	private readonly GitObjectReader _objects;
	private readonly GitTrees _trees;
	private readonly GitMergeTree _merge;
	private readonly string[] _sides;
	private HashSet<string>? _before;

	private ConflictMarkerSearch(GitClient git, string directory, GitObjectReader objects, GitMergeTree merge, string ours, string theirs)
	{
		_git = git;
		_directory = directory;
		_objects = objects;
		_trees = new GitTrees(objects);
		_merge = merge;
		_sides = [ours, theirs];
	}

	/// <summary>Finds the files that conflicted and still have conflict markers. A file that is binary or too large has no lines to search, and neither has a link. A marker that a version of the file before the merge already had is not a leftover, and neither is one in a file that stood in one of the parents just as it is, whatever it was called there.</summary>
	/// <param name="git">The git client.</param>
	/// <param name="directory">A directory of the repository, which has the merge commit and both its parents.</param>
	/// <param name="merge">git's own merge of the two parents.</param>
	/// <param name="ours">The merge commit's first parent.</param>
	/// <param name="theirs">Its second parent.</param>
	/// <param name="resolution">The merge commit.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The files, under the names the merge commit has them by, in order.</returns>
	/// <exception cref="GitException">The repository could not be read.</exception>
	public static async Task<IReadOnlyList<GitPath>> FindAsync(GitClient git, string directory, GitMergeTree merge, string ours, string theirs, string resolution, CancellationToken cancellationToken)
	{
		await using GitObjectReader objects = git.OpenObjects(directory);

		return await new ConflictMarkerSearch(git, directory, objects, merge, ours, theirs).FindAsync(resolution, cancellationToken);
	}

	private async Task<IReadOnlyList<GitPath>> FindAsync(string resolution, CancellationToken cancellationToken)
	{
		SortedSet<GitPath> found = [];
		List<GitConflict> gone = [];
		foreach (GitConflict conflict in _merge.Conflicts)
		{
			if (await _trees.FindAsync(resolution, conflict.Path, cancellationToken) is { IsFile: true } file)
			{
				if (await HasMarkersAsync(file, [conflict], [], cancellationToken))
				{
					found.Add(conflict.Path);
				}
			}
			else if (await _trees.FindAsync(_merge.Tree, conflict.Path, cancellationToken) is { IsFile: true })
			{
				gone.Add(conflict);
			}
		}

		if (gone.Count == 0)
		{
			return [.. found];
		}

		// The resolution deleted the file, or has it under another name, which can be git's doing: a file with a folder in its way is called name~side, and the git that merged may call the side by another name than this one. So whatever is where git's merge has nothing is searched too.
		foreach ((GitPath path, GitObject added) in await _git.ListAddedAsync(_directory, _merge.Tree, resolution, cancellationToken))
		{
			if (added.IsFile && await HasMarkersAsync(added, gone, [HeadingUnderline], cancellationToken))
			{
				found.Add(path);
			}
		}

		return [.. found];
	}

	private async Task<bool> HasMarkersAsync(GitObject file, IReadOnlyList<GitConflict> conflicts, IReadOnlyList<string> known, CancellationToken cancellationToken)
	{
		// Most resolutions have no line that looks like a marker, and then there is nothing to compare with.
		if (await ReadTextAsync(file.Id, cancellationToken) is not string text || !ConflictMarkers.HasUnresolved(text, known) || await WasBeforeAsync(file, cancellationToken))
		{
			return false;
		}

		List<string?> versions = [.. known];
		foreach (string version in await VersionsAsync(conflicts, cancellationToken))
		{
			versions.Add(await ReadTextAsync(version, cancellationToken));
		}

		return ConflictMarkers.HasUnresolved(text, versions);
	}

	// What each side had: the files at every name git gives the conflict, and the contents the merge itself compared, which are the only trace of a file that one side moved and the other changed where it was. git makes some of those contents up: when a file was moved on both sides, or two files to one name, it merges each by itself first and writes markers into the result. So they count only when a side has them.
	private async Task<IReadOnlySet<string>> VersionsAsync(IReadOnlyList<GitConflict> conflicts, CancellationToken cancellationToken)
	{
		HashSet<string> versions = [];
		foreach (GitConflict conflict in conflicts)
		{
			foreach (GitPath name in _merge.NamesOf(conflict.Path))
			{
				foreach (string side in _sides)
				{
					if (await _trees.FindAsync(side, name, cancellationToken) is { IsFile: true } version)
					{
						versions.Add(version.Id);
					}
				}
			}

			foreach (GitObject? compared in new[] { conflict.Ours, conflict.Theirs })
			{
				if (compared is { IsFile: true } && await WasBeforeAsync(compared, cancellationToken))
				{
					versions.Add(compared.Id);
				}
			}
		}

		return versions;
	}

	// Whether a side of the merge has a file with exactly this content, under any name.
	private async Task<bool> WasBeforeAsync(GitObject file, CancellationToken cancellationToken)
	{
		if (_before is null)
		{
			HashSet<string> before = [];
			foreach (string side in _sides)
			{
				before.UnionWith(await _git.ListContentsAsync(_directory, side, cancellationToken));
			}

			_before = before;
		}

		return _before.Contains(file.Id);
	}

	// Each byte becomes one character, so lines that differ only in bytes that are not text still differ.
	private async Task<string?> ReadTextAsync(string blob, CancellationToken cancellationToken)
	{
		return await _objects.ReadBlobAsync(blob, MaxFileBytes, cancellationToken) is ReadOnlyMemory<byte> content && !content.Span[..Math.Min(content.Length, BinaryCheckBytes)].Contains((byte)0) ? Encoding.Latin1.GetString(content.Span) : null;
	}
}
