namespace Pyxie.Runtime.Git;

/// <summary>Follows the symbolic links of a commit in the commit's own trees, one name at a time and by the rules of a Linux file system. No file system takes part, so the answer is what the commit holds, whatever a working tree holds, and no name ever goes to git as an argument.</summary>
public sealed class GitLinks
{
	// Linux gives up on a path after this many links, which also ends every circle.
	private const int MaxLinksFollowed = 40;

	// Linux allows no longer path, in a link or anywhere else.
	private const int MaxTextBytes = 4095;

	private readonly GitObjectReader _objects;
	private readonly GitTrees _trees;
	private readonly Dictionary<string, GitPath?> _texts = [];

	/// <summary>Initializes a new instance of the <see cref="GitLinks"/> class.</summary>
	/// <param name="objects">The repository's objects.</param>
	/// <param name="trees">The repository's trees.</param>
	public GitLinks(GitObjectReader objects, GitTrees trees)
	{
		_objects = objects;
		_trees = trees;
	}

	/// <summary>Reads what is written in a link.</summary>
	/// <param name="link">The link.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The path in it, or <see langword="null"/> when it is empty or no file system would take it.</returns>
	/// <exception cref="GitException">The repository could not be read.</exception>
	public async Task<GitPath?> ReadAsync(GitObject link, CancellationToken cancellationToken)
	{
		if (!_texts.TryGetValue(link.Id, out GitPath? text))
		{
			text = await _objects.ReadBlobAsync(link.Id, MaxTextBytes, cancellationToken) is { IsEmpty: false } bytes && !bytes.Span.Contains((byte)0) ? new GitPath(bytes.Span) : null;
			_texts.Add(link.Id, text);
		}

		return text;
	}

	/// <summary>Follows a link to the end, through the links it leads to and those on the way.</summary>
	/// <param name="folder">The folder the link is in.</param>
	/// <param name="link">The link.</param>
	/// <param name="linksFollowed">How many links were followed to get to that folder, which count too.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The file or folder it leads to, or <see langword="null"/> when it leads nowhere in the commit: to nothing, to a submodule, out of the repository, to an absolute path, which a commit cannot hold, or in a circle.</returns>
	/// <exception cref="GitException">The repository could not be read.</exception>
	public async Task<GitLinkDestination?> FollowAsync(GitFolder folder, GitObject link, int linksFollowed, CancellationToken cancellationToken)
	{
		Stack<GitPath> names = [];
		if (++linksFollowed > MaxLinksFollowed || !await TryPushNamesAsync(names, link, cancellationToken))
		{
			return null;
		}

		while (names.TryPop(out GitPath name))
		{
			if (name.Bytes.Span is [] or [(byte)'.'])
			{
				continue;
			}

			if (name.Bytes.Span is [(byte)'.', (byte)'.'])
			{
				if (folder.Parent is not GitFolder parent)
				{
					return null;
				}

				folder = parent;

				continue;
			}

			if (!(await _trees.ListAsync(folder.Tree, cancellationToken)).TryGetValue(name, out GitObject? found))
			{
				return null;
			}

			if (found.IsFolder)
			{
				folder = folder.Enter(name, found.Id);
			}
			else if (found.IsLink)
			{
				if (++linksFollowed > MaxLinksFollowed || !await TryPushNamesAsync(names, found, cancellationToken))
				{
					return null;
				}
			}
			else
			{
				// A name after a file, and a slash after it too, asks for a folder.
				return found.IsFile && names.Count == 0 ? new GitLinkDestination(found, Folder: null, linksFollowed) : null;
			}
		}

		return new GitLinkDestination(File: null, folder, linksFollowed);
	}

	private async Task<bool> TryPushNamesAsync(Stack<GitPath> names, GitObject link, CancellationToken cancellationToken)
	{
		if (await ReadAsync(link, cancellationToken) is not GitPath text || text.Bytes.Span[0] == '/')
		{
			return false;
		}

		foreach (GitPath name in text.Split().Reverse())
		{
			names.Push(name);
		}

		return true;
	}
}
