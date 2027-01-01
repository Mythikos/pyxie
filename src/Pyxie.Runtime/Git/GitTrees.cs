namespace Pyxie.Runtime.Git;

/// <summary>Looks paths up in the trees of a repository, one folder at a time and by git's own bytes, so a path never goes to git as an argument, where one that is not text could not be written. Each folder is read once: a tree's hash is its content.</summary>
public sealed class GitTrees
{
	private readonly GitObjectReader _objects;
	private readonly Dictionary<string, IReadOnlyDictionary<GitPath, GitObject>> _trees = [];

	/// <summary>Initializes a new instance of the <see cref="GitTrees"/> class.</summary>
	/// <param name="objects">The repository's objects.</param>
	public GitTrees(GitObjectReader objects)
	{
		_objects = objects;
	}

	/// <summary>Lists a folder.</summary>
	/// <param name="tree">The full hash of the folder's tree, or of a commit for its root.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>What it holds, by name.</returns>
	/// <exception cref="GitException">There is no such tree.</exception>
	public async Task<IReadOnlyDictionary<GitPath, GitObject>> ListAsync(string tree, CancellationToken cancellationToken)
	{
		if (!_trees.TryGetValue(tree, out IReadOnlyDictionary<GitPath, GitObject>? entries))
		{
			entries = await _objects.ReadTreeAsync(tree, cancellationToken);
			_trees.Add(tree, entries);
		}

		return entries;
	}

	/// <summary>Finds what is at a path.</summary>
	/// <param name="tree">The full hash of the tree, or of a commit for its root.</param>
	/// <param name="path">The path from that tree.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The file, folder, link, or submodule at exactly that path, or <see langword="null"/> when there is none. A link on the way is not followed.</returns>
	/// <exception cref="GitException">There is no such tree.</exception>
	public async Task<GitObject?> FindAsync(string tree, GitPath path, CancellationToken cancellationToken)
	{
		GitObject? found = null;
		foreach (GitPath name in path.Split())
		{
			if (found is { IsFolder: false })
			{
				return null;
			}

			if (!(await ListAsync(found?.Id ?? tree, cancellationToken)).TryGetValue(name, out found))
			{
				return null;
			}
		}

		return found;
	}

	/// <summary>Enters a folder by its path.</summary>
	/// <param name="commit">The full hash of the commit.</param>
	/// <param name="names">The names of the folders on the way, from the root.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The folder, with those above it.</returns>
	/// <exception cref="GitException">There is no such folder in the commit.</exception>
	public async Task<GitFolder> EnterAsync(string commit, IEnumerable<GitPath> names, CancellationToken cancellationToken)
	{
		GitFolder folder = GitFolder.RootOf(commit);
		foreach (GitPath name in names)
		{
			folder = (await ListAsync(folder.Tree, cancellationToken)).TryGetValue(name, out GitObject? found) && found.IsFolder ? folder.Enter(name, found.Id) : throw new GitException($"There is no folder {folder.Path.Append(name)} in {commit}.");
		}

		return folder;
	}
}
