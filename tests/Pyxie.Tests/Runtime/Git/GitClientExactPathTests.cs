using System.Text;

using Pyxie.Runtime.Git;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Git;

/// <summary>git allows nearly any byte in a name, and every list of paths Pyxie reads from it keeps the names apart: a carriage return is not a line feed, and a byte that is not text is not another one. Everything here is read from commits, so it holds for names the machine's file system does not allow.</summary>
public sealed class GitClientExactPathTests
{
	// As C escapes for git, and as one character for each byte for the test.
	private static readonly string[] s_escaped = [@"p\none", @"p\r\none", @"p\rone", @"p\tone", @"p\376", @"p\377"];
	private static readonly GitPath[] s_paths = [.. new[] { "p\none", "p\r\none", "p\rone", "p\tone", "p\u00FE", "p\u00FF" }.Select(Path).Order()];

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	private static GitPath Path(string bytes)
	{
		return new GitPath(Encoding.Latin1.GetBytes(bytes));
	}

	// The hash of a content, from a file whose name can be an argument.
	private static async Task<string> BlobAsync(TempGitRepository repository, string branch, string content)
	{
		await repository.CommitPathsAsync(branch, ["plain.txt"], content);

		return await repository.GetHashAsync($"{branch}:plain.txt");
	}

	[Fact]
	public async Task MergeTreeAsync_ListsEachConflictedPathWithTheVersionOfEachSide()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string ours = await repository.CommitPathsAsync("ours", s_escaped, "ours");
		string theirs = await repository.CommitPathsAsync("theirs", s_escaped, "theirs");

		GitMergeTree merge = await repository.Git.MergeTreeAsync(repository.Folder, ours, theirs, Token);

		Assert.False(merge.IsClean, "Both sides added the same files with different contents.");
		Assert.Equal(s_paths, merge.Conflicts.Select(conflict => conflict.Path));
		string oursBlob = await BlobAsync(repository, "plain-ours", "ours");
		string theirsBlob = await BlobAsync(repository, "plain-theirs", "theirs");
		Assert.All(merge.Conflicts, conflict => Assert.Equal((new GitObject("100644", oursBlob), new GitObject("100644", theirsBlob)), (conflict.Ours, conflict.Theirs)));
		Assert.Empty(merge.ConflictsInNoFile());
		Assert.All(merge.Messages, message => Assert.DoesNotContain(message.Text, character => char.IsControl(character)));
		Assert.Contains(@"CONFLICT (add/add): Merge conflict in p\rone", merge.Messages.Select(message => message.Text));
	}

	[Fact]
	public async Task ListChangedAsync_ListsWhatIsNewOrDifferentWithItsFullPath()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string before = await repository.CommitChangesAsync("files", "folder/changed = before; folder/same = same; folder/gone = gone; now a link = text");
		string after = await repository.CommitChangesAsync("files", "folder/changed = after; - folder/gone; folder/p\\rone = new; now a link -> folder/same");

		IReadOnlyDictionary<GitPath, GitObject> changed = await repository.Git.ListChangedAsync(repository.Folder, before, after, Token);

		Assert.Equal([Path("folder/changed"), Path("folder/p\rone"), Path("now a link")], changed.Keys.Order());
		Assert.Equal((true, false), (changed[Path("folder/changed")].IsFile, changed[Path("now a link")].IsFile));
		Assert.Equal(await BlobAsync(repository, "plain-after", "after"), changed[Path("folder/changed")].Id);
		Assert.Empty(await repository.Git.ListChangedAsync(repository.Folder, after, after, Token));
	}

	[Fact]
	public async Task FindLinesWithAsync_FindsTheWholeLinesThatHoldATextWhateverTheFilesAre()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string one = await repository.CommitChangesAsync("one", "a/p\\rone = x <<<<<<< [HEAD] é\r\nother\n<<<<<<< [HEAD]; b:c = .; link -> <<<<<<< link; binary = \0<<<<<<< [HEAD] in it");
		string two = await repository.CommitChangesAsync("two", "a/p\\none = || a\n-- b; other = <<<<<<< [HEAD]");

		IReadOnlySet<string> found = await repository.Git.FindLinesWithAsync(repository.Folder, [one, two], ["<<<<<<< [", "||", "-- ", "gone"], Token);

		Assert.Equal(["\0<<<<<<< [HEAD] in it", "-- b", "<<<<<<< [HEAD]", "x <<<<<<< [HEAD] \u00C3\u00A9", "|| a"], found.Order(StringComparer.Ordinal));
		Assert.Empty(await repository.Git.FindLinesWithAsync(repository.Folder, [one, two], ["gone"], Token));
		await Assert.ThrowsAsync<GitException>(() => repository.Git.FindLinesWithAsync(repository.Folder, [new string('1', 40)], ["gone"], Token));
	}

	[Fact]
	public async Task ListMatchingAsync_ListsWhatThePathspecsMatchAndALinkAsItself()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string commit = await repository.CommitChangesAsync("files", "a\\rb/KEEP = text; a\\nb/keep -> KEEP; keep/inside = text; x/keep @; other = text");

		IReadOnlyDictionary<GitPath, GitObject> files = await repository.Git.ListMatchingAsync(repository.Folder, commit, [":(icase,glob)**/keep"], Token);

		Assert.Equal([(@"""a\nb/keep""", "120000"), (@"""a\rb/KEEP""", "100644"), ("x/keep", "160000")], files.Select(file => (file.Key.ToString(), file.Value.Mode)).Order());
		Assert.Empty(await repository.Git.ListMatchingAsync(repository.Folder, commit, ["gone"], Token));
	}

	[Fact]
	public async Task ListTreeAsync_KeepsTheLineBreaksInNames()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string commit = await repository.CommitPathsAsync("files", [@"p\none", @"p\r\none", @"p\rone"], "content");

		IReadOnlyList<GitTreeEntry>? entries = await repository.Git.ListTreeAsync(repository.Folder, commit, string.Empty, Token);

		Assert.NotNull(entries);
		Assert.Equal(["README.md", "p\none", "p\r\none", "p\rone"], entries.Select(entry => entry.Name).Order(StringComparer.Ordinal));
	}

	[Fact]
	public async Task GetCommitAsync_KeepsTheLineBreaksAndTabsInTheNamesOfChangedFiles()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string commit = await repository.CommitPathsAsync("files", [@"p\none", @"p\rone", @"p\tone\ttwo", @"\nfirst"], "content");

		GitCommitDetail? detail = await repository.Git.GetCommitAsync(repository.Folder, commit, 10_000, Token);

		Assert.NotNull(detail);
		Assert.Equal(["\nfirst", "p\tone\ttwo", "p\none", "p\rone"], detail.Files.Select(file => file.Path));
		Assert.All(detail.Files, file => Assert.Equal((1, 0), (file.Additions, file.Deletions)));
	}
}
