using System.Collections.Immutable;
using System.Globalization;

using Pyxie.Runtime.Git;
using Pyxie.Runtime.Sandboxes;

namespace Pyxie.Runtime.Workspaces;

/// <summary>Works out the files that steer a harness as a commit of the target branch has them, for a workspace that holds another branch's files. A link among them is the danger: it stays what it was, and what it leads to is the other branch's. So a link only stays a link when it leads to another file on this list, and otherwise what it leads to in the commit is listed in its place. The links are followed in the commit's trees, never in a file system.</summary>
internal sealed class TargetSteeringFiles
{
	// Links to folders with links to folders multiply, so a small commit can stand for any number of files.
	private const int MaxEntriesBehindLinks = 100_000;

	private readonly GitClient _git;
	private readonly string _directory;
	private readonly GitTrees _trees;
	private readonly GitLinks _links;
	private readonly SortedDictionary<GitPath, GitObject> _files = [];
	private int _entriesBehindLinks;

	private TargetSteeringFiles(GitClient git, string directory, GitObjectReader objects)
	{
		_git = git;
		_directory = directory;
		_trees = new GitTrees(objects);
		_links = new GitLinks(objects, _trees);
	}

	/// <summary>Lists the files.</summary>
	/// <param name="git">The git client.</param>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="commit">The full hash of the target branch's commit.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>What belongs at each steering path: files, submodules, and the links that lead to others of these. Every path is matched by <see cref="SteeringFiles.Pathspecs"/>. A link that leads nowhere in the commit is not listed, because the workspace could have something there.</returns>
	/// <exception cref="GitException">The repository could not be read.</exception>
	/// <exception cref="SandboxException">A link stands for more files than Pyxie writes.</exception>
	public static async Task<IReadOnlyDictionary<GitPath, GitObject>> ListAsync(GitClient git, string directory, string commit, CancellationToken cancellationToken)
	{
		await using GitObjectReader objects = git.OpenObjects(directory);
		TargetSteeringFiles target = new(git, directory, objects);
		await target.ReadAsync(commit, cancellationToken);

		return target._files;
	}

	private async Task ReadAsync(string commit, CancellationToken cancellationToken)
	{
		List<SteeringLink> links = [];
		foreach ((GitPath path, GitObject file) in await _git.ListMatchingAsync(_directory, commit, SteeringFiles.Pathspecs, cancellationToken))
		{
			if (!file.IsLink)
			{
				_files.Add(path, file);
			}
			else if (await FollowAsync(commit, path, file, cancellationToken) is SteeringLink link)
			{
				links.Add(link);
			}
		}

		await PlaceAsync(links, cancellationToken);
	}

	private async Task<SteeringLink?> FollowAsync(string commit, GitPath path, GitObject file, CancellationToken cancellationToken)
	{
		GitFolder folder = await _trees.EnterAsync(commit, path.Split().SkipLast(1), cancellationToken);
		if (await _links.FollowAsync(folder, file, linksFollowed: 0, cancellationToken) is not GitLinkDestination destination)
		{
			return null;
		}

		// A folder with the name of a steering file steers nothing, and its files would be the workspace's own.
		if (destination.Folder is not null && !SteeringFiles.IsInFolder(path))
		{
			return null;
		}

		return new SteeringLink(path, folder, file, destination, await _links.ReadAsync(file, cancellationToken) is GitPath text ? NeighborOf(folder, text) : null);
	}

	// Starts with every link that could stay one, and replaces those that lead to nothing on the list, until each one left leads to something on it. Then every folder on a link's way holds something on the list, so writing the list makes it a folder, whatever the workspace has there.
	private async Task PlaceAsync(IReadOnlyList<SteeringLink> links, CancellationToken cancellationToken)
	{
		foreach (SteeringLink link in links)
		{
			_files.Add(link.Path, link.Link);
		}

		List<SteeringLink> staying = [.. links];
		while (true)
		{
			HashSet<GitPath> folders = ListFolders();
			List<SteeringLink> replaced = [.. staying.Where(link => !LeadsToListed(link, folders))];
			if (replaced.Count == 0)
			{
				return;
			}

			foreach (SteeringLink link in replaced)
			{
				staying.Remove(link);
				_files.Remove(link.Path);
				await AddAsync(link, link.Path, link.Destination, Above(link.Folder), cancellationToken);
			}
		}
	}

	// A folder counts only when everything in it steers a harness. In any other, the files that do not are the workspace's own.
	private bool LeadsToListed(SteeringLink link, HashSet<GitPath> folders)
	{
		return link.Neighbor is GitPath path && (_files.ContainsKey(path) || (folders.Contains(path) && SteeringFiles.IsInFolder(path)));
	}

	private HashSet<GitPath> ListFolders()
	{
		HashSet<GitPath> folders = [];
		foreach (GitPath file in _files.Keys)
		{
			GitPath folder = default;
			foreach (GitPath name in file.Split().SkipLast(1))
			{
				folder = folder.Append(name);
				folders.Add(folder);
			}
		}

		return folders;
	}

	// Lists a file at a path, or all that a folder holds below it. Links in the folder lead where they do from where they really are. A folder is not entered again inside itself.
	private async Task AddAsync(SteeringLink link, GitPath path, GitLinkDestination destination, ImmutableHashSet<GitPath> above, CancellationToken cancellationToken)
	{
		if (destination.File is GitObject file)
		{
			_files.Add(path, file);

			return;
		}

		if (destination.Folder is not GitFolder folder || above.Contains(folder.Path))
		{
			return;
		}

		ImmutableHashSet<GitPath> inside = above.Add(folder.Path);
		foreach ((GitPath name, GitObject entry) in await _trees.ListAsync(folder.Tree, cancellationToken))
		{
			if (++_entriesBehindLinks > MaxEntriesBehindLinks)
			{
				throw new SandboxException(string.Create(CultureInfo.InvariantCulture, $"The target branch's link {link.Path} leads to more than {MaxEntriesBehindLinks} files, so Pyxie cannot give the agent the target branch's version of them."));
			}

			GitLinkDestination? found = entry switch
			{
				{ IsFile: true } => destination with { File = entry, Folder = null },
				{ IsFolder: true } => destination with { Folder = folder.Enter(name, entry.Id) },
				{ IsLink: true } => await _links.FollowAsync(folder, entry, destination.LinksFollowed, cancellationToken),
				_ => null,
			};

			if (found is not null)
			{
				await AddAsync(link, path.Append(name), found, inside, cancellationToken);
			}
		}
	}

	private static ImmutableHashSet<GitPath> Above(GitFolder folder)
	{
		ImmutableHashSet<GitPath> above = [];
		for (GitFolder? current = folder; current is not null; current = current.Parent)
		{
			above = above.Add(current.Path);
		}

		return above;
	}

	// The path that "../docs/AGENTS.md" names from a folder. Up is only safe before the first name: after one it would depend on whether that name is a link.
	private static GitPath? NeighborOf(GitFolder folder, GitPath text)
	{
		GitFolder? from = folder;
		GitPath? path = null;
		foreach (GitPath name in text.Split())
		{
			if (name.Bytes.Span is [(byte)'.'] && path is null)
			{
				continue;
			}

			if (name.Bytes.Span is [(byte)'.', (byte)'.'] && path is null)
			{
				from = from?.Parent;
			}
			else if (from is null || name.Bytes.Span is [] or [(byte)'.'] or [(byte)'.', (byte)'.'])
			{
				return null;
			}
			else
			{
				path = (path ?? from.Path).Append(name);
			}
		}

		return path;
	}
}
