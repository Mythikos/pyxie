using Pyxie.Runtime.Git;
using Pyxie.Runtime.Workspaces;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Workspaces;

/// <summary>Every file that conflicted is searched in the merge commit, by git's own bytes and hashes, whatever its name is. The commits are made by git itself, so the names need not be ones the machine allows.</summary>
public sealed class ConflictMarkerSearchTests
{
	private const string Unresolved = "<<<<<<< HEAD\nours\n=======\ntheirs\n>>>>>>> main\n";

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	private static async Task<IReadOnlyList<string>> SearchAsync(TempGitRepository repository)
	{
		string ours = await repository.GetHashAsync("ours");
		string theirs = await repository.GetHashAsync("theirs");
		GitMergeTree merge = await repository.Git.MergeTreeAsync(repository.Folder, ours, theirs, Token);
		Assert.False(merge.IsClean, "The sides must conflict for a search to have a reason.");

		return [.. (await ConflictMarkerSearch.FindAsync(repository.Git, repository.Folder, merge, ours, theirs, await repository.GetHashAsync("resolution"), Token)).Select(path => path.ToString())];
	}

	[Theory]
	[InlineData(@"p\rone", @"p\none")]
	[InlineData(@"p\none", @"p\rone")]
	[InlineData(@"p\r\none", @"p\none")]
	[InlineData(@"p\377", @"p\376")]
	[InlineData(@"p\376", @"p\377")]
	public async Task FindAsync_ForTwoNamesThatWouldBeTheSameText_FindsTheOneWithMarkersLeft(string unresolved, string resolved)
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.CommitPathsAsync("ours", [unresolved, resolved], "ours");
		await repository.CommitPathsAsync("theirs", [unresolved, resolved], "theirs");
		await repository.CommitPathsAsync("resolution", [resolved], "both");
		await repository.CommitPathsAsync("resolution", [unresolved], Unresolved);

		Assert.Equal([$"\"{unresolved}\""], await SearchAsync(repository));
	}

	[Fact]
	public async Task FindAsync_ForALinkWhereAFileConflicted_HasNoLinesToSearch()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.CommitPathsAsync("ours", ["file"], "ours");
		await repository.CommitPathsAsync("theirs", ["file"], "theirs");
		await repository.CommitPathsAsync("resolution", ["file"], "<<<<<<< HEAD", TempGitRepository.LinkMode);

		Assert.Empty(await SearchAsync(repository));
	}

	[Fact]
	public async Task FindAsync_ForAMarkerThatIsNotQuiteTheOneTheFileHadBefore_FindsIt()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.CommitPathsAsync("ours", ["file"], "ours");
		await repository.CommitPathsAsync("theirs", ["file"], "theirs\n<<<<<<< example");
		await repository.CommitPathsAsync("resolution", ["file"], "both\n<<<<<<< example");
		Assert.Empty(await SearchAsync(repository));

		await repository.CommitPathsAsync("resolution", ["file"], "both\n<<<<<<< example\u00A0");

		Assert.Equal(["file"], await SearchAsync(repository));
	}

	[Fact]
	public async Task FindAsync_ForAFileLargerThanItSearches_LeavesItOut()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.CommitPathsAsync("ours", ["file"], "ours");
		await repository.CommitPathsAsync("theirs", ["file"], "theirs");
		await repository.CommitPathsAsync("resolution", ["file"], Unresolved + new string('x', 8 * 1024 * 1024));

		Assert.Empty(await SearchAsync(repository));
	}
}
