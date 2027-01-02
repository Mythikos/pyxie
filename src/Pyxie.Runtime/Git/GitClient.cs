using System.Globalization;
using System.Text;

using Pyxie.Data.Services.Pipeline;
using Pyxie.Runtime.Processes;
using Pyxie.Runtime.Workspaces;

namespace Pyxie.Runtime.Git;

/// <summary>Runs the git command line for Pyxie, always in a repository Pyxie trusts (the hub, or a source it imports): browsing it, moving branches, merging without a checkout, and moving commits in and out of sandboxes as bundles. It never runs in an agent's repository, whose own settings could make git run the agent's code. Every call names the directory it works in. Commands never prompt (credentials come from git's own credential helpers), and every commit Pyxie writes is made by <see cref="PyxieIdentity"/>, whatever identity the repository or the machine has configured. A command that prints more than Pyxie reads is a <see cref="GitException"/>, also for a method that has an empty answer for a command that failed; only a diff for people to read is shortened.</summary>
public sealed class GitClient
{
	private const char FieldSeparator = '\0';
	private const char RecordSeparator = '\u001e';

	// The fields of a commit, in the order ParseCommit reads them. The last one is the card a Pyxie merge commit landed, from its trailer: git joins the values of several such trailers with a comma, so only a commit with exactly one is read as a card.
	private const string CommitFormat = "%H%x00%h%x00%P%x00%an%x00%ae%x00%aI%x00%s%x00%(trailers:key=" + PipelineContract.CardTrailerKey + ",valueonly,separator=%x2C)";
	private const int CommitFieldCount = 8;

	// The most output of a command Pyxie parses. Lists of files, branches, and commits stay far below it, and it keeps what a repository can make Pyxie hold in memory bounded.
	private const int MaxParsedOutputLength = 64 * 1024 * 1024;

	// The most output of a failed command that goes into its message.
	private const int MaxMessageOutputLength = 1_000_000;

	private static readonly TimeSpan s_commandTimeout = TimeSpan.FromMinutes(5);

	// A command that changes the repository is not cancelled part-way, so it gets longer to finish: a large checkout or a slow hook.
	private static readonly TimeSpan s_changeTimeout = TimeSpan.FromMinutes(30);
	private static readonly TimeSpan s_cloneTimeout = TimeSpan.FromMinutes(60);

	private static readonly Dictionary<string, string> s_environment = new(GitEnvironment.Pathspecs)
	{
		["GIT_TERMINAL_PROMPT"] = "0",
		["GIT_OPTIONAL_LOCKS"] = "0",
		["GIT_EDITOR"] = "true",
		["GIT_MERGE_AUTOEDIT"] = "no",
	};

	private readonly ProcessRunner _runner;
	private readonly int _maxParsedOutputLength;

	/// <summary>Initializes a new instance of the <see cref="GitClient"/> class.</summary>
	/// <param name="runner">The runner that starts git.</param>
	public GitClient(ProcessRunner runner)
		: this(runner, MaxParsedOutputLength)
	{
	}

	/// <summary>Initializes a new instance of the <see cref="GitClient"/> class with its own limit on the output it parses.</summary>
	/// <param name="runner">The runner that starts git.</param>
	/// <param name="maxParsedOutputLength">The most characters of a command's output Pyxie parses; a command that prints more fails.</param>
	internal GitClient(ProcessRunner runner, int maxParsedOutputLength)
	{
		_runner = runner;
		_maxParsedOutputLength = maxParsedOutputLength;
	}

	/// <summary>Finds the top of the working tree that contains a path.</summary>
	/// <param name="path">A directory inside a working tree.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The full path of the working tree's top directory, or <see langword="null"/> when the path is not inside one.</returns>
	public async Task<string?> FindTopLevelAsync(string path, CancellationToken cancellationToken)
	{
		ProcessResult result = await RunAsync(path, ["rev-parse", "--show-toplevel"], cancellationToken);

		return result.Succeeded && result.StandardOutput.Trim() is { Length: > 0 } top ? Path.GetFullPath(top) : null;
	}

	/// <summary>Gets the branch checked out in a working tree.</summary>
	/// <param name="workingTree">The working tree.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The branch name, or <see langword="null"/> when HEAD is detached.</returns>
	public async Task<string?> GetCurrentBranchAsync(string workingTree, CancellationToken cancellationToken)
	{
		// The full ref, not --short: git shortens a branch that shares its name with a tag to heads/<name>.
		ProcessResult result = await RunAsync(workingTree, ["symbolic-ref", "--quiet", "HEAD"], cancellationToken, workingTreeOnly: true);
		const string heads = "refs/heads/";

		return result.Succeeded && result.StandardOutput.Trim() is { Length: > 0 } reference && reference.StartsWith(heads, StringComparison.Ordinal) ? reference[heads.Length..] : null;
	}

	/// <summary>Determines whether a local branch exists.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="branch">The branch name.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns><see langword="true"/> when <c>refs/heads/</c><paramref name="branch"/> exists.</returns>
	public async Task<bool> BranchExistsAsync(string directory, string branch, CancellationToken cancellationToken)
	{
		ProcessResult result = await RunAsync(directory, ["show-ref", "--verify", "--quiet", $"refs/heads/{branch}"], cancellationToken);

		return result.Succeeded;
	}

	/// <summary>Determines whether a name is a valid branch name.</summary>
	/// <param name="directory">A directory to run git in.</param>
	/// <param name="name">The candidate name.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns><see langword="true"/> when git accepts it as a branch name.</returns>
	public async Task<bool> IsValidBranchNameAsync(string directory, string name, CancellationToken cancellationToken)
	{
		ProcessResult result = await RunAsync(directory, ["check-ref-format", "--branch", name], cancellationToken);

		return result.Succeeded;
	}

	/// <summary>Lists the local branches, most recently committed first.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The branches.</returns>
	public async Task<IReadOnlyList<GitBranch>> ListBranchesAsync(string directory, CancellationToken cancellationToken)
	{
		string output = await RunCheckedAsync(directory, ["for-each-ref", "--sort=-committerdate", "--format=%(refname:lstrip=2)%00%(objectname)%00%(committerdate:iso-strict)%00%(subject)%1e", "refs/heads"], cancellationToken);

		List<GitBranch> branches = [];
		foreach (string record in Records(output))
		{
			string[] fields = record.Split(FieldSeparator);
			if (fields.Length >= 4)
			{
				branches.Add(new GitBranch(fields[0], fields[1], ParseUtc(fields[2]), fields[3]));
			}
		}

		return branches;
	}

	/// <summary>Resolves a revision to a commit.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="revision">A branch, tag, or hash.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The full commit hash, or <see langword="null"/> when the revision does not name a commit.</returns>
	public async Task<string?> ResolveCommitAsync(string directory, string revision, CancellationToken cancellationToken)
	{
		ProcessResult result = await RunAsync(directory, ["rev-parse", "--verify", "--quiet", "--end-of-options", $"{revision}^{{commit}}"], cancellationToken);

		return result.Succeeded && result.StandardOutput.Trim() is { Length: > 0 } sha ? sha : null;
	}

	/// <summary>Lists a directory at a revision: directories first, then files, each by name.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="revision">The commit to look at.</param>
	/// <param name="path">The directory's path from the repository root, with forward slashes; empty for the root.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The entries, or <see langword="null"/> when the path is not a directory at that revision.</returns>
	public async Task<IReadOnlyList<GitTreeEntry>?> ListTreeAsync(string directory, string revision, string path, CancellationToken cancellationToken)
	{
		string normalized = path.Trim('/');
		string treeish = normalized.Length == 0 ? $"{revision}^{{tree}}" : $"{revision}:{normalized}";
		ProcessResult result = await RunAsync(directory, ["ls-tree", "-l", "-z", "--end-of-options", treeish], cancellationToken, limit: GitOutputLimit.Exact(_maxParsedOutputLength));
		if (!result.Succeeded)
		{
			return null;
		}

		List<GitTreeEntry> entries = [];
		foreach (ReadOnlyMemory<byte> record in GitRecords.Split(ExactOutputOf(result)))
		{
			(string[] words, GitPath entryPath) = GitRecords.ParseEntry(record, words: 4);
			string name = entryPath.Text;
			GitTreeEntryKind kind = words[1] switch
			{
				"tree" => GitTreeEntryKind.Directory,
				"commit" => GitTreeEntryKind.Submodule,
				_ => GitTreeEntryKind.File,
			};

			long? size = kind == GitTreeEntryKind.File && long.TryParse(words[3], NumberStyles.None, CultureInfo.InvariantCulture, out long bytes) ? bytes : null;
			entries.Add(new GitTreeEntry(name, normalized.Length == 0 ? name : $"{normalized}/{name}", kind, size));
		}

		return [.. entries.OrderBy(entry => entry.Kind == GitTreeEntryKind.Directory ? 0 : 1).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)];
	}

	/// <summary>Opens the repository for reading many trees and contents by their hashes.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <returns>The reader, which the caller disposes.</returns>
	public GitObjectReader OpenObjects(string directory)
	{
		return new GitObjectReader(() => _runner.TryStart(CreateRequest(directory, ["cat-file", "--batch-command"], s_environment, s_commandTimeout), out string? problem) ?? throw new GitException($"git cat-file failed: {problem}"), _maxParsedOutputLength);
	}

	/// <summary>Lists what one tree holds at paths where another holds something else, or nothing. A file that moved is listed where it went.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="before">The full hash of the tree or commit to compare with.</param>
	/// <param name="after">The full hash of the tree or commit whose changes are listed.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The files, links, and submodules <paramref name="after"/> has, by their full path. What it no longer has is not listed.</returns>
	/// <exception cref="GitException">There is no such tree.</exception>
	public async Task<IReadOnlyDictionary<GitPath, GitObject>> ListChangedAsync(string directory, string before, string after, CancellationToken cancellationToken)
	{
		return await ListChangedAsync(directory, before, after, [], cancellationToken);
	}

	/// <summary>Finds the lines of some commits' files that hold at least one of some texts, files git takes for binary included.</summary>
	/// <param name="directory">The repository's directory.</param>
	/// <param name="commits">The full hashes of the commits.</param>
	/// <param name="texts">The texts, in ASCII, each within one line.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The lines without their line breaks, each once, with one character for each byte.</returns>
	/// <exception cref="GitException">There is no such commit.</exception>
	public async Task<IReadOnlySet<string>> FindLinesWithAsync(string directory, IReadOnlyList<string> commits, IReadOnlyCollection<string> texts, CancellationToken cancellationToken)
	{
		// Looking for several texts at once, git goes to the end of the file after every line it finds when one of them is not in the rest of it.
		IReadOnlySet<string>[] found = await Task.WhenAll(texts.Select(FindAsync));

		return found.SelectMany(lines => lines).ToHashSet();

		async Task<IReadOnlySet<string>> FindAsync(string text)
		{
			ProcessResult result = await RunAsync(directory, ["grep", "-h", "--text", "--no-color", "--no-line-number", "--no-column", "--no-textconv", "--no-recurse-submodules", "--fixed-strings", "-e", text, .. commits, "--"], cancellationToken, limit: GitOutputLimit.Exact(_maxParsedOutputLength));

			// git exits with 1 when nothing matches.
			if (!result.Succeeded && result is not { Outcome: ProcessOutcome.Exited, ExitCode: 1 })
			{
				throw Failure("grep", result);
			}

			return Encoding.Latin1.GetString(ExactOutputOf(result).Span).Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0).ToHashSet();
		}
	}

	/// <summary>Lists the files of a commit that pathspecs match, byte for byte.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="commit">The full hash of the commit.</param>
	/// <param name="pathspecs">The pathspecs.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The files, links, and submodules, by their full path. A link is listed as itself, and nothing below it is.</returns>
	/// <exception cref="GitException">There is no such commit.</exception>
	public async Task<IReadOnlyDictionary<GitPath, GitObject>> ListMatchingAsync(string directory, string commit, IReadOnlyList<string> pathspecs, CancellationToken cancellationToken)
	{
		// ls-tree takes no pathspecs, so the commit is compared with a tree that holds nothing, whose hash depends on the repository's hash function. Nothing is written to git's input, which makes that tree.
		string nothing = (await RunCheckedAsync(directory, ["hash-object", "-t", "tree", "--stdin"], cancellationToken)).Trim();

		return await ListChangedAsync(directory, nothing, commit, pathspecs, cancellationToken);
	}

	/// <summary>Reads a file at a revision.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="revision">The commit to look at.</param>
	/// <param name="path">The file's path from the repository root, with forward slashes.</param>
	/// <param name="maxBytes">The largest file whose text is read.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The content, or <see langword="null"/> when the path is not a file at that revision.</returns>
	public async Task<GitFileContent?> ReadFileAsync(string directory, string revision, string path, int maxBytes, CancellationToken cancellationToken)
	{
		string normalized = path.Trim('/');
		string objectName = $"{revision}:{normalized}";

		ProcessResult type = await RunAsync(directory, ["cat-file", "-t", "--end-of-options", objectName], cancellationToken);
		if (!type.Succeeded || type.StandardOutput.Trim() != "blob")
		{
			return null;
		}

		string sizeText = await RunCheckedAsync(directory, ["cat-file", "-s", "--end-of-options", objectName], cancellationToken);
		long size = long.Parse(sizeText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture);
		if (size > maxBytes)
		{
			return new GitFileContent(normalized, size, IsBinary: false, IsTooLarge: true, Text: null);
		}

		ProcessResult content = await RunAsync(directory, ["cat-file", "blob", "--end-of-options", objectName], cancellationToken, limit: GitOutputLimit.Parsed(maxBytes + 1024));
		if (!content.Succeeded)
		{
			throw Failure("cat-file", content);
		}

		bool binary = content.StandardOutput.Contains('\0', StringComparison.Ordinal);

		return new GitFileContent(normalized, size, binary, IsTooLarge: false, binary ? null : content.StandardOutput);
	}

	/// <summary>Lists commits reachable from a revision, newest first.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="revision">The commit to start from.</param>
	/// <param name="skip">How many commits to skip, for paging.</param>
	/// <param name="take">How many commits to return.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The commits; empty when the revision does not exist.</returns>
	public async Task<IReadOnlyList<GitCommit>> LogAsync(string directory, string revision, int skip, int take, CancellationToken cancellationToken)
	{
		return await ReadLogAsync(directory, revision, skip, take, firstParentOnly: false, cancellationToken);
	}

	/// <summary>Lists commits along the first parent only, newest first: what landed on a branch, each merge as one entry instead of every commit the merge brought in.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="revision">The commit to start from, or a revision range such as <c>cardTip..targetTip</c>: the commits reachable from the second that are not reachable from the first.</param>
	/// <param name="skip">How many commits to skip, for paging.</param>
	/// <param name="take">How many commits to return.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The commits; empty when the revision or range does not exist or holds none.</returns>
	public async Task<IReadOnlyList<GitCommit>> LogFirstParentAsync(string directory, string revision, int skip, int take, CancellationToken cancellationToken)
	{
		return await ReadLogAsync(directory, revision, skip, take, firstParentOnly: true, cancellationToken);
	}

	/// <summary>Gets a commit's parents.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="revision">The commit.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The full hashes of its parents, in order: none for a root commit, two or more for a merge.</returns>
	/// <exception cref="GitException">The revision does not name a commit.</exception>
	public async Task<IReadOnlyList<string>> GetParentsAsync(string directory, string revision, CancellationToken cancellationToken)
	{
		string output = await RunCheckedAsync(directory, ["log", "--max-count=1", "--format=%P", "--end-of-options", $"{revision}^{{commit}}"], cancellationToken);

		return [.. output.Split([' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)];
	}

	/// <summary>Shows how a merge commit resolved its conflicts: <c>git show --remerge-diff</c>, which merges the commit's parents again, with the conflict markers a person would have seen, and diffs that against the commit. A merge that was clean shows nothing, and a commit that is not a merge shows its own changes. git writes the merged trees to a temporary object directory of the repository while it runs and removes it again.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="commit">The merge commit.</param>
	/// <param name="maxLength">The most characters of diff to return; a longer diff keeps its beginning and its end with a marker for what was cut.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The diff; empty when the merge was clean.</returns>
	/// <exception cref="GitException">git could not show the commit.</exception>
	public async Task<string> RemergeDiffAsync(string directory, string commit, int maxLength, CancellationToken cancellationToken)
	{
		ProcessResult result = await RunAsync(directory, ["show", "--remerge-diff", "--format=", "--no-color", "--end-of-options", commit], cancellationToken, limit: GitOutputLimit.Excerpt(maxLength));
		if (!result.Succeeded)
		{
			throw Failure("show", result);
		}

		return result.StandardOutput.Trim('\n', '\r');
	}

	/// <summary>Gets a commit with its full message, the files it changed, and its diff, compared with its first parent.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="revision">The commit.</param>
	/// <param name="maxPatchLength">The most characters of diff to return.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The commit, or <see langword="null"/> when it does not exist.</returns>
	public async Task<GitCommitDetail?> GetCommitAsync(string directory, string revision, int maxPatchLength, CancellationToken cancellationToken)
	{
		ProcessResult meta = await RunAsync(directory, ["show", "-s", $"--format={CommitFormat}%x00%B", "--end-of-options", $"{revision}^{{commit}}"], cancellationToken);
		if (!meta.Succeeded)
		{
			return null;
		}

		string[] fields = meta.StandardOutput.Split(FieldSeparator);
		if (ParseCommit(fields) is not GitCommit commit)
		{
			return null;
		}

		string message = fields.Length > CommitFieldCount ? fields[CommitFieldCount].Trim() : commit.Subject;
		// Compared with the first parent explicitly: diff-tree ignores --first-parent, so a merge would otherwise also show what the other parent brought in.
		string[] range = commit.ParentShas.Count > 0 ? [commit.ParentShas[0], commit.Sha] : ["--root", commit.Sha];
		ReadOnlyMemory<byte> numstat = await RunExactAsync(directory, ["diff-tree", "-r", "-M", "--no-commit-id", "--numstat", "-z", .. range], cancellationToken);
		ProcessResult patch = await RunAsync(directory, ["diff-tree", "-r", "-M", "--no-commit-id", "-p", .. range], cancellationToken, limit: GitOutputLimit.Excerpt(maxPatchLength));

		return new GitCommitDetail(commit, message, ParseNumstat(numstat), patch.StandardOutput);
	}

	/// <summary>Gets the repository's common git directory, shared by all its worktrees.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The full path.</returns>
	public async Task<string> GetCommonDirectoryAsync(string directory, CancellationToken cancellationToken)
	{
		string output = await RunCheckedAsync(directory, ["rev-parse", "--path-format=absolute", "--git-common-dir"], cancellationToken);

		return Path.GetFullPath(output.Trim());
	}

	/// <summary>Deletes a local branch whether or not it was merged.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="branch">The branch.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task that completes when the branch is gone.</returns>
	public async Task DeleteBranchAsync(string directory, string branch, CancellationToken cancellationToken)
	{
		await RunCheckedAsync(directory, ["branch", "-D", branch], cancellationToken, GitAccess.Change);
	}

	/// <summary>Resolves a revision that must exist.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="revision">The revision.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The full object hash.</returns>
	public async Task<string> RevParseAsync(string directory, string revision, CancellationToken cancellationToken)
	{
		string output = await RunCheckedAsync(directory, ["rev-parse", "--verify", "--end-of-options", revision], cancellationToken);

		return output.Trim();
	}

	/// <summary>Determines whether one commit is an ancestor of (or the same as) another.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="ancestor">The possible ancestor.</param>
	/// <param name="descendant">The possible descendant.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns><see langword="true"/> when <paramref name="descendant"/> contains <paramref name="ancestor"/>.</returns>
	public async Task<bool> IsAncestorAsync(string directory, string ancestor, string descendant, CancellationToken cancellationToken)
	{
		ProcessResult result = await RunAsync(directory, ["merge-base", "--is-ancestor", ancestor, descendant], cancellationToken);

		return result switch
		{
			{ Outcome: ProcessOutcome.Exited, ExitCode: 0 } => true,
			{ Outcome: ProcessOutcome.Exited, ExitCode: 1 } => false,
			_ => throw Failure("merge-base", result),
		};
	}

	/// <summary>Creates a commit object from a tree and parents without touching any branch or working tree. The commit is authored and committed by <see cref="PyxieIdentity"/>, whatever identity the repository or the machine has configured, because the commit is Pyxie's own.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="tree">The tree.</param>
	/// <param name="parents">The parent commits, in order.</param>
	/// <param name="message">The commit message. A git trailer, such as <c>Pyxie-Card: 3</c>, must be the last paragraph to be read as one.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The new commit's hash.</returns>
	public async Task<string> CommitTreeAsync(string directory, string tree, IReadOnlyList<string> parents, string message, CancellationToken cancellationToken)
	{
		List<string> arguments = ["commit-tree", tree];
		foreach (string parent in parents)
		{
			arguments.Add("-p");
			arguments.Add(parent);
		}

		arguments.Add("-m");
		arguments.Add(message);

		string output = await RunCheckedAsync(directory, arguments, cancellationToken, GitAccess.Change, environment: PyxieIdentity.Environment);

		return output.Trim();
	}

	/// <summary>Merges two commits without a working tree, the way <c>git merge</c> would, and writes the merged tree.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="ours">The commit merged into.</param>
	/// <param name="theirs">The commit merged in.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The merged tree, whether the merge is clean, and what conflicts; with conflicts, the tree holds conflict markers and must not be committed.</returns>
	/// <exception cref="GitException">git could not merge them for another reason.</exception>
	public async Task<GitMergeTree> MergeTreeAsync(string directory, string ours, string theirs, CancellationToken cancellationToken)
	{
		ProcessResult result = await RunAsync(directory, ["-c", "merge.conflictStyle=merge", "merge-tree", "--write-tree", "-z", ours, theirs], cancellationToken, GitAccess.Change, limit: GitOutputLimit.Exact(_maxParsedOutputLength));
		// git also exits with 1, and prints nothing for programs, when a revision does not exist.
		ReadOnlyMemory<byte> output = result.ExactOutput?.Bytes ?? default;
		if (result.Outcome != ProcessOutcome.Exited || result.ExitCode is not (0 or 1) || output.IsEmpty)
		{
			throw Failure("merge-tree", result);
		}

		return ParseMergeTree(GitRecords.Split(output), isClean: result.ExitCode == 0);
	}

	/// <summary>Writes a bundle: a file that carries commits from one repository to another without either running anything of the other's.</summary>
	/// <param name="directory">A directory of the repository the commits are in.</param>
	/// <param name="bundlePath">The bundle file to write.</param>
	/// <param name="revisions">What goes in: branches as full ref names, and <c>^commit</c> for commits the receiver already has.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task that completes when the bundle is written.</returns>
	public async Task CreateBundleAsync(string directory, string bundlePath, IReadOnlyList<string> revisions, CancellationToken cancellationToken)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(bundlePath) ?? directory);
		await RunCheckedAsync(directory, ["bundle", "create", "--quiet", bundlePath, .. revisions], cancellationToken, GitAccess.Change);
	}

	/// <summary>Checks that a bundle is a bundle and that the repository has every commit it builds on.</summary>
	/// <param name="directory">A directory of the receiving repository.</param>
	/// <param name="bundlePath">The bundle file.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task that completes when the bundle is found sound.</returns>
	/// <exception cref="GitException">The bundle is not sound.</exception>
	public async Task VerifyBundleAsync(string directory, string bundlePath, CancellationToken cancellationToken)
	{
		// Without --quiet git names the commits the repository lacks; on success it lists the bundle's refs, which nobody reads.
		await RunCheckedAsync(directory, ["bundle", "verify", bundlePath], cancellationToken);
	}

	/// <summary>
	/// Fetches one branch from a bundle into a ref the caller chooses, checking every object it brings. Nothing the bundle names other than the source of <paramref name="refspec"/> is taken.
	/// </summary>
	/// <param name="directory">A directory of the receiving repository.</param>
	/// <param name="bundlePath">The bundle file.</param>
	/// <param name="refspec">An explicit refspec, such as <c>+refs/heads/pyxie/card-1:refs/pyxie/incoming/card-1</c>.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task that completes when the ref is written.</returns>
	/// <exception cref="GitException">An object fails git's checks, or the bundle cannot be fetched. The repository takes nothing.</exception>
	public async Task FetchBundleAsync(string directory, string bundlePath, string refspec, CancellationToken cancellationToken)
	{
		await CheckBundleObjectsAsync(directory, bundlePath, cancellationToken);
		await RunCheckedAsync(directory, ["-c", "fetch.fsckObjects=true", "fetch", "--quiet", "--no-tags", "--no-write-fetch-head", "--no-recurse-submodules", bundlePath, refspec], cancellationToken, GitAccess.Change);
	}

	/// <summary>Deletes a ref, if it is there.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="name">The full ref name.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task that completes when the ref is gone.</returns>
	public async Task DeleteRefAsync(string directory, string name, CancellationToken cancellationToken)
	{
		await RunCheckedAsync(directory, ["update-ref", "-d", name], cancellationToken, GitAccess.Change);
	}

	/// <summary>Moves a branch to a commit only if it still points where the caller last saw it.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="branch">The branch.</param>
	/// <param name="newCommit">The commit to move it to.</param>
	/// <param name="expectedCommit">The commit it must point at now.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns><see langword="true"/> when the branch moved; <see langword="false"/> when it had moved meanwhile.</returns>
	/// <exception cref="GitException">git could not move the branch for another reason, such as a lock file or a permission error.</exception>
	public async Task<bool> TryMoveBranchAsync(string directory, string branch, string newCommit, string expectedCommit, CancellationToken cancellationToken)
	{
		ProcessResult result = await RunAsync(directory, ["update-ref", "-m", "pyxie: merge", $"refs/heads/{branch}", newCommit, expectedCommit], cancellationToken, GitAccess.Change);
		if (result.Succeeded)
		{
			return true;
		}

		// update-ref fails the same way for a lost compare-and-swap and for everything else, so the branch is read back to tell them apart.
		ProcessResult current = await RunAsync(directory, ["rev-parse", "--verify", "--quiet", $"refs/heads/{branch}"], CancellationToken.None);
		if (current.Succeeded && current.StandardOutput.Trim() != expectedCommit)
		{
			return false;
		}

		throw Failure("update-ref", result);
	}

	/// <summary>Clones a repository as a bare repository: it has no files checked out, HEAD names the source's checked-out branch, and every branch of the source is a branch of the clone. The clone shares no files with a local source.</summary>
	/// <param name="url">The URL or path to clone.</param>
	/// <param name="destination">The folder to clone into; it must not exist.</param>
	/// <param name="cancellationToken">A token to cancel the clone.</param>
	/// <returns>git's result: a failure says why in its output.</returns>
	public async Task<ProcessResult> CloneBareAsync(string url, string destination, CancellationToken cancellationToken)
	{
		string parent = Path.GetDirectoryName(destination) ?? throw new ArgumentException($"The clone destination {destination} has no parent folder.", nameof(destination));
		Directory.CreateDirectory(parent);

		// A local clone would otherwise hardlink the source's object files, so anything done to the clone's files (clearing read-only flags to delete it, say) would reach the source.
		return await RunAsync(parent, ["clone", "--bare", "--no-hardlinks", "--", url, destination], cancellationToken, limit: GitOutputLimit.Excerpt(MaxMessageOutputLength), timeout: s_cloneTimeout);
	}

	/// <summary>Sets up a fresh bare clone as a hub that people push to and pull from. The clone's remote for the source is removed, so the hub keeps no way back to it: only Pyxie decides what goes to or comes from the source. Its <see cref="HubHooks"/> leave people's own branches to them, keep the target branch from being rewritten or deleted, because card branches are built on it, and keep pushes off the pipeline's <c>pyxie/</c> branches.</summary>
	/// <param name="repository">The bare clone.</param>
	/// <param name="branch">The target branch.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task that completes when the hub is set up.</returns>
	public async Task SetUpHubAsync(string repository, string branch, CancellationToken cancellationToken)
	{
		await RunCheckedAsync(repository, ["remote", "remove", "origin"], cancellationToken, GitAccess.Change);
		await RunCheckedAsync(repository, ["config", HubHooks.TargetBranchKey, branch], cancellationToken, GitAccess.Change);

		// A hooks folder set in the person's global git config would replace the hub's own, and the hub's protection with it; the hub's own setting wins over a global one.
		string hooks = Path.Combine(await GetCommonDirectoryAsync(repository, cancellationToken), "hooks");
		await RunCheckedAsync(repository, ["config", "core.hooksPath", hooks], cancellationToken, GitAccess.Change);
		await HubHooks.WriteAsync(hooks, cancellationToken);
	}

	/// <summary>Writes the files of a commit to a zip file, inside one folder.</summary>
	/// <param name="directory">A directory of the repository.</param>
	/// <param name="revision">The commit, branch, or tag.</param>
	/// <param name="folder">The folder the files are put in inside the zip.</param>
	/// <param name="zipPath">The zip file to write; it is replaced if it exists.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task that completes when the zip file is written.</returns>
	public async Task ArchiveAsync(string directory, string revision, string folder, string zipPath, CancellationToken cancellationToken)
	{
		await RunCheckedAsync(directory, ["archive", "--format=zip", $"--prefix={folder}/", "-o", zipPath, "--end-of-options", revision], cancellationToken);
	}

	private async Task<IReadOnlyList<GitCommit>> ReadLogAsync(string directory, string revision, int skip, int take, bool firstParentOnly, CancellationToken cancellationToken)
	{
		List<string> arguments = ["log", $"--format={CommitFormat}%x1e", $"--skip={skip}", $"--max-count={take}"];
		if (firstParentOnly)
		{
			arguments.Add("--first-parent");
		}

		arguments.Add("--end-of-options");
		arguments.Add(revision);

		ProcessResult result = await RunAsync(directory, arguments, cancellationToken);
		if (!result.Succeeded)
		{
			return [];
		}

		List<GitCommit> commits = [];
		foreach (string record in Records(result.StandardOutput))
		{
			if (ParseCommit(record.Split(FieldSeparator)) is GitCommit commit)
			{
				commits.Add(commit);
			}
		}

		return commits;
	}

	private static IEnumerable<string> Records(string output)
	{
		return output.Split(RecordSeparator).Select(record => record.Trim('\n', '\r')).Where(record => record.Length > 0);
	}

	private static GitCommit? ParseCommit(string[] fields)
	{
		if (fields.Length < CommitFieldCount)
		{
			return null;
		}

		string[] parents = fields[2].Split(' ', StringSplitOptions.RemoveEmptyEntries);

		return new GitCommit(fields[0].Trim(), fields[1], parents, fields[3], fields[4], ParseUtc(fields[5]), fields[6].TrimEnd('\n'), ParseCardId(fields[7]));
	}

	// A commit that landed one card has exactly one card trailer: a whole number of at least 1. None, several (git joins them with a comma), or anything else is not a landed card.
	private static int? ParseCardId(string trailerValues)
	{
		return int.TryParse(trailerValues.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int cardId) && cardId > 0 ? cardId : null;
	}

	private static DateTime ParseUtc(string value)
	{
		return DateTimeOffset.TryParse(value.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset parsed) ? parsed.UtcDateTime : DateTime.MinValue;
	}

	// The merged tree, then "mode hash stage<TAB>path" for each side of each conflicted path, an empty field, and the messages: how many paths, the paths, the type, and the text. Stage 1 is what both sides started from, 2 is ours, and 3 is theirs. Only the exit code says whether the merge is clean: some conflicts are in no path.
	private static GitMergeTree ParseMergeTree(IReadOnlyList<ReadOnlyMemory<byte>> fields, bool isClean)
	{
		string tree = GitRecords.Text(fields[0]);
		if (isClean)
		{
			return new GitMergeTree(tree, IsClean: true, [], []);
		}

		int next = 1;
		List<GitConflict> conflicts = [];
		for (; next < fields.Count && !fields[next].IsEmpty; next++)
		{
			(string[] words, GitPath path) = GitRecords.ParseEntry(fields[next], words: 3);
			GitObject version = new(words[0], words[1]);
			if (conflicts.Count == 0 || conflicts[^1].Path != path)
			{
				conflicts.Add(new GitConflict(path, null, null));
			}

			conflicts[^1] = words[2] switch
			{
				"2" => conflicts[^1] with { Ours = version },
				"3" => conflicts[^1] with { Theirs = version },
				_ => conflicts[^1],
			};
		}

		List<GitMergeMessage> messages = [];
		for (next++; next < fields.Count;)
		{
			if (!int.TryParse(GitRecords.Text(fields[next]), NumberStyles.None, CultureInfo.InvariantCulture, out int paths) || paths > fields.Count - next - 3)
			{
				throw GitRecords.Unreadable();
			}

			next++;
			GitPath[] about = [.. fields.Skip(next).Take(paths).Select(path => new GitPath(path.Span))];
			next += paths;
			messages.Add(new GitMergeMessage(GitRecords.Text(fields[next]), GitText.Escape(fields[next + 1].Span.TrimEnd((byte)'\n'), quoted: false), about));
			next += 2;
		}

		return new GitMergeTree(tree, IsClean: false, conflicts, messages);
	}

	// With -z, an entry is "added<TAB>deleted<TAB>path<NUL>", or for a rename "added<TAB>deleted<TAB><NUL>old<NUL>new<NUL>"; binary files count "-".
	private static List<GitChangedFile> ParseNumstat(ReadOnlyMemory<byte> output)
	{
		List<GitChangedFile> files = [];
		IReadOnlyList<ReadOnlyMemory<byte>> fields = GitRecords.Split(output);

		for (int index = 0; index < fields.Count; index++)
		{
			ReadOnlyMemory<byte> entry = fields[index];
			int first = entry.Span.IndexOf((byte)'\t');
			int second = first < 0 ? -1 : entry.Span[(first + 1)..].IndexOf((byte)'\t') + first + 1;
			if (second <= first)
			{
				throw GitRecords.Unreadable();
			}

			int? additions = ParseCount(entry[..first]);
			int? deletions = ParseCount(entry[(first + 1)..second]);
			ReadOnlyMemory<byte> path = entry[(second + 1)..];
			if (!path.IsEmpty)
			{
				files.Add(new GitChangedFile(new GitPath(path.Span).Text, null, additions, deletions));
			}
			else if (index + 2 < fields.Count)
			{
				files.Add(new GitChangedFile(new GitPath(fields[index + 2].Span).Text, new GitPath(fields[index + 1].Span).Text, additions, deletions));
				index += 2;
			}
			else
			{
				throw GitRecords.Unreadable();
			}
		}

		return files;

		static int? ParseCount(ReadOnlyMemory<byte> field)
		{
			return int.TryParse(field.Span, NumberStyles.None, CultureInfo.InvariantCulture, out int count) ? count : null;
		}
	}

	// Git before 2.46 ignores fetch.fsckObjects when it fetches from a bundle, and Ubuntu 24.04 has 2.43. So git unpacks the bundle into a store of its own, which borrows what the repository has, and runs the check a fetch runs on what came out before the repository takes any of it.
	private async Task CheckBundleObjectsAsync(string directory, string bundlePath, CancellationToken cancellationToken)
	{
		string objects = Path.GetFullPath((await RunCheckedAsync(directory, ["rev-parse", "--git-path", "objects"], cancellationToken)).Trim(), Path.GetFullPath(directory));
		string quarantine = $"{Path.GetFullPath(bundlePath)}.{Guid.NewGuid():N}.objects";
		Dictionary<string, string> environment = new() { ["GIT_OBJECT_DIRECTORY"] = quarantine };
		try
		{
			Directory.CreateDirectory(Path.Combine(quarantine, "info"));
			await File.WriteAllTextAsync(Path.Combine(quarantine, "info", "alternates"), $"{objects.Replace(Path.DirectorySeparatorChar, '/')}\n", cancellationToken);
			await CheckAsync(["bundle", "unbundle", Path.GetFullPath(bundlePath)]);
			foreach (string pack in Directory.GetFiles(Path.Combine(quarantine, "pack"), "*.pack"))
			{
				await CheckAsync(["index-pack", "--strict", "-o", Path.Combine(quarantine, "checked.idx"), pack]);
			}
		}
		finally
		{
			try
			{
				Folders.Delete(quarantine);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				// A virus scanner can hold a new file open for a moment on Windows. The objects have been checked by now, so sound work is not refused for it: what stays goes with the folder the bundle is in.
			}
		}

		async Task CheckAsync(IReadOnlyList<string> arguments)
		{
			ProcessResult result = await RunAsync(directory, arguments, cancellationToken, GitAccess.Change, environment: environment);
			if (!result.Succeeded)
			{
				throw Failure("fetch", result);
			}
		}
	}

	private async Task<IReadOnlyDictionary<GitPath, GitObject>> ListChangedAsync(string directory, string before, string after, IReadOnlyList<string> pathspecs, CancellationToken cancellationToken)
	{
		IReadOnlyList<ReadOnlyMemory<byte>> fields = GitRecords.Split(await RunExactAsync(directory, ["diff-tree", "-r", "-z", "--raw", "--no-renames", "--no-abbrev", "--diff-filter=d", "--end-of-options", before, after, "--", .. pathspecs], cancellationToken));

		// An entry is ":mode mode id id letter", before and after, and then the path as a field of its own.
		Dictionary<GitPath, GitObject> changed = [];
		for (int index = 0; index < fields.Count; index += 2)
		{
			string[] words = GitRecords.Text(fields[index]).Split(' ');
			if (words.Length != 5 || index + 1 == fields.Count)
			{
				throw GitRecords.Unreadable();
			}

			changed.Add(new GitPath(fields[index + 1].Span), new GitObject(words[1], words[3]));
		}

		return changed;
	}

	private static ProcessRequest CreateRequest(string directory, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, TimeSpan timeout)
	{
		return new ProcessRequest("git", ["-c", "core.quotepath=off", "-c", "color.ui=never", .. arguments], directory) { Timeout = timeout, MaxOutputLength = MaxMessageOutputLength, Environment = environment };
	}

	private static GitException Failure(string command, ProcessResult result)
	{
		string reason = result.Outcome switch
		{
			ProcessOutcome.NotStarted => result.StartError ?? "git could not start.",
			ProcessOutcome.TimedOut => "it timed out.",
			_ => $"exit code {result.ExitCode}.",
		};

		string output = result.Output.Trim();

		return new GitException(output.Length == 0 ? $"git {command} failed: {reason}" : $"git {command} failed: {reason}\n{output}");
	}

	private async Task<string> RunCheckedAsync(
		string directory,
		IReadOnlyList<string> arguments,
		CancellationToken cancellationToken,
		GitAccess access = GitAccess.Read,
		bool workingTreeOnly = false,
		IReadOnlyDictionary<string, string>? environment = null)
	{
		ProcessResult result = await RunAsync(directory, arguments, cancellationToken, access, workingTreeOnly, environment: environment);

		return result.Succeeded ? result.StandardOutput : throw Failure(CommandName(arguments), result);
	}

	// The whole output of a command that must succeed, byte for byte.
	private async Task<ReadOnlyMemory<byte>> RunExactAsync(string directory, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
	{
		ProcessResult result = await RunAsync(directory, arguments, cancellationToken, limit: GitOutputLimit.Exact(_maxParsedOutputLength));

		return result.Succeeded ? ExactOutputOf(result) : throw Failure(CommandName(arguments), result);
	}

	private static ReadOnlyMemory<byte> ExactOutputOf(ProcessResult result)
	{
		return (result.ExactOutput ?? throw new InvalidOperationException("The command was not asked for its exact output.")).Bytes;
	}

	// The first argument that is not an option of git's own or a setting given with -c.
	private static string CommandName(IReadOnlyList<string> arguments)
	{
		return arguments.FirstOrDefault(argument => !argument.StartsWith('-') && !argument.Contains('=', StringComparison.Ordinal)) ?? "command";
	}

	/// <summary>
	/// Runs git. A command that changes the repository is not cancelled once started (see <see cref="GitAccess.Change"/>). A command on a working tree (<paramref name="workingTreeOnly"/>) never looks above it for a repository, so a working tree that lost its <c>.git</c> fails instead of reaching a repository around it. Output is taken to be parsed unless <paramref name="limit"/> says it is an excerpt, and a command that prints more than can be parsed is a <see cref="GitException"/>, whatever its exit code: what is left of it must never be read as the whole answer. The same goes for exact output whose end Pyxie did not reach.
	/// </summary>
	private async Task<ProcessResult> RunAsync(string directory, IReadOnlyList<string> arguments, CancellationToken cancellationToken, GitAccess access = GitAccess.Read, bool workingTreeOnly = false, GitOutputLimit? limit = null, TimeSpan? timeout = null, IReadOnlyDictionary<string, string>? environment = null)
	{
		cancellationToken.ThrowIfCancellationRequested();

		Dictionary<string, string> variables = new(s_environment);
		if (workingTreeOnly && Path.GetDirectoryName(Path.GetFullPath(directory)) is string parent)
		{
			variables["GIT_CEILING_DIRECTORIES"] = parent;
		}

		if (environment is not null)
		{
			foreach ((string name, string value) in environment)
			{
				variables[name] = value;
			}
		}

		GitOutputLimit outputLimit = limit ?? GitOutputLimit.Parsed(_maxParsedOutputLength);
		ProcessRequest request = CreateRequest(directory, arguments, variables, timeout ?? (access == GitAccess.Change ? s_changeTimeout : s_commandTimeout)) with
		{
			MaxStandardOutputLength = outputLimit.Length,
			ExactOutputLimit = outputLimit.IsExact ? outputLimit.Length : null,
		};

		ProcessResult result = await _runner.RunAsync(request, access == GitAccess.Change ? CancellationToken.None : cancellationToken);
		if (result.Outcome != ProcessOutcome.Exited)
		{
			return result;
		}

		if ((result.IsStandardOutputCut || result.ExactOutput is { IsCut: true }) && !outputLimit.MayBeCut)
		{
			throw new GitException(string.Create(CultureInfo.InvariantCulture, $"git {CommandName(arguments)} printed more than Pyxie can read, which is {outputLimit.Length} {(outputLimit.IsExact ? "bytes" : "characters")}."));
		}

		if (result.ExactOutput is { IsUnfinished: true })
		{
			throw new GitException($"git {CommandName(arguments)} ended, but a process it left running held its output open, so Pyxie cannot tell whether it read all of it.");
		}

		return result;
	}
}
