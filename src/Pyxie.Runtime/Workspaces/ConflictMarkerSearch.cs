using Pyxie.Runtime.Git;

namespace Pyxie.Runtime.Workspaces;

/// <summary>Searches a merge commit for conflict markers that whoever resolved it left behind, wherever they ended up: in the file that conflicted, in another name for it, or in any other file. The markers of the merge Pyxie started are known by their length (see <see cref="MergeMarkers"/>). An agent can also merge in a way of its own, and then a marker of another length counts unless a parent of the merge has the same line. What the files held is read from the repository by git's own bytes and hashes, so there is no name it cannot search.</summary>
internal sealed class ConflictMarkerSearch
{
	private readonly GitClient _git;
	private readonly string _directory;
	private readonly GitObjectReader _objects;
	private readonly GitMergeTree _merge;
	private readonly MergeMarkers _markers;
	private readonly SeparatorPlaces _places;
	private readonly string[] _sides;
	private readonly HashSet<GitPath> _conflicted;

	private ConflictMarkerSearch(GitClient git, string directory, GitObjectReader objects, GitMergeTree merge, MergeMarkers markers, SeparatorPlaces places, string ours, string theirs)
	{
		_git = git;
		_directory = directory;
		_objects = objects;
		_merge = merge;
		_markers = markers;
		_places = places;
		_sides = [ours, theirs];
		_conflicted = [.. merge.Conflicts.Select(conflict => conflict.Path)];
	}

	/// <summary>Finds the files that still have conflict markers, among those that conflicted and those the merge commit has differently from git's own merge. Files that are binary or too large have no lines to search, and neither have links.</summary>
	/// <param name="git">The git client.</param>
	/// <param name="directory">A directory of the repository, which has the merge commit and both its parents.</param>
	/// <param name="merge">git's own merge of the two parents.</param>
	/// <param name="ours">The merge commit's first parent.</param>
	/// <param name="theirs">Its second parent.</param>
	/// <param name="resolution">The merge commit.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The first marker of each file, in the order of the names the merge commit has the files by.</returns>
	/// <exception cref="GitException">The repository could not be read.</exception>
	public static async Task<IReadOnlyList<LeftMarker>> FindAsync(GitClient git, string directory, GitMergeTree merge, string ours, string theirs, string resolution, CancellationToken cancellationToken)
	{
		MergeMarkers markers = await MergeMarkers.ChooseAsync(git, directory, merge, ours, theirs, cancellationToken);
		await using GitObjectReader objects = git.OpenObjects(directory);
		GitTrees trees = new(objects);

		SeparatorPlaces places = new();
		foreach (GitConflict conflict in merge.Conflicts)
		{
			if (await trees.FindAsync(merge.Tree, conflict.Path, cancellationToken) is { IsFile: true } merged && await TextLines.ReadAsync(objects, merged.Id, cancellationToken) is string[] lines)
			{
				places.Add(lines, ours, theirs);
			}
		}

		return await new ConflictMarkerSearch(git, directory, objects, merge, markers, places, ours, theirs).FindAsync(trees, resolution, cancellationToken);
	}

	private async Task<IReadOnlyList<LeftMarker>> FindAsync(GitTrees trees, string resolution, CancellationToken cancellationToken)
	{
		// What git merged by itself has no markers, and a conflict that was committed as git left it is not a change.
		Dictionary<GitPath, GitObject> written = new(await _git.ListChangedAsync(_directory, _merge.Tree, resolution, cancellationToken));
		foreach (GitPath path in _conflicted)
		{
			if (await trees.FindAsync(resolution, path, cancellationToken) is GitObject file)
			{
				written[path] = file;
			}
		}

		SortedDictionary<GitPath, int> left = [];
		List<(GitPath Path, int Line, string[] Markers)> shorter = [];
		foreach ((GitPath path, GitObject file) in written)
		{
			if (!file.IsFile || await TextLines.ReadAsync(_objects, file.Id, cancellationToken) is not string[] lines)
			{
				continue;
			}

			if (FindIn(lines, _conflicted.Contains(path)) is int line)
			{
				left[path] = line;
				continue;
			}

			// Such a line alone is ordinary text when it is this short, so only a whole conflict counts.
			shorter.AddRange(ConflictMarkers.FindConflicts(lines).Where(conflict => ConflictMarkers.LengthOf(lines[conflict.Open]) < ConflictMarkers.Length).Select(conflict => (path, conflict.Open, new[] { lines[conflict.Open], lines[conflict.Close] })));
		}

		if (shorter.Count > 0)
		{
			IReadOnlySet<string> before = await _git.FindLinesWithAsync(_directory, _sides, [.. shorter.SelectMany(conflict => conflict.Markers).Select(marker => marker[..(ConflictMarkers.LengthOf(marker) + 1)]).Distinct()], cancellationToken);
			foreach ((GitPath path, int line, _) in shorter.Where(conflict => !conflict.Markers.All(before.Contains)))
			{
				left.TryAdd(path, line);
			}
		}

		return [.. left.Select(marker => new LeftMarker(marker.Key, marker.Value + 1))];
	}

	// The first marker of a usual length or more.
	private int? FindIn(string[] lines, bool isConflicted)
	{
		List<int> left = [];
		List<int> separators = [];
		for (int index = 0; index < lines.Length; index++)
		{
			int length = ConflictMarkers.LengthOf(lines[index]);
			if (length < ConflictMarkers.Length)
			{
				continue;
			}

			bool isGits = length == _markers.Length || (length == _markers.Length + 1 && _places.HasLongerMarkers);
			if (!ConflictMarkers.IsSeparator(lines[index]))
			{
				if (isGits || !_markers.LinesBefore.Contains(lines[index]))
				{
					left.Add(index);
				}
			}
			else if (isGits)
			{
				(isConflicted ? left : separators).Add(index);
			}
		}

		left.AddRange(_places.Find(lines, separators));

		return left.Count == 0 ? null : left.Min();
	}
}
