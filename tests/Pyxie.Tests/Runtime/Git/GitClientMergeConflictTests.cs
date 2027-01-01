using Pyxie.Runtime.Git;
using Pyxie.Runtime.Processes;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Git;

/// <summary>What <see cref="GitClient.MergeTreeAsync"/> says about a merge that is not as simple as two versions of one file: git decides whether the merge is clean, not the number of files that conflict.</summary>
public sealed class GitClientMergeConflictTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact]
	public async Task MergeTreeAsync_WhenTheConflictIsInNoFile_IsNotCleanAndSaysWhatConflicts()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await SplitFolder.AddAsync(repository);
		await repository.CreateBranchAsync("split");
		string added = await repository.CommitFileAsync(SplitFolder.AddedFile, "added");
		await using ClonedRepository clone = await ClonedRepository.CreateAsync(repository);
		await clone.RunGitAsync("checkout", "--quiet", "split");
		await SplitFolder.SplitAsync(clone);
		await repository.RunGitAsync("fetch", "--quiet", clone.Folder, "split:split");

		GitMergeTree merge = await repository.Git.MergeTreeAsync(repository.Folder, "split", added, Token);

		Assert.False(merge.IsClean, "git exits with 1: it cannot tell where the added file belongs.");
		Assert.Empty(merge.Conflicts);
		Assert.StartsWith("CONFLICT (directory rename split): ", Assert.Single(merge.ConflictsInNoFile()), StringComparison.Ordinal);
	}

	[Fact]
	public async Task MergeTreeAsync_WhenAFolderIsInTheWayOfAFile_NamesBothPathsOfTheConflict()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string ours = await repository.CommitPathsAsync("ours", ["thing"], "a file");
		string theirs = await repository.CommitPathsAsync("theirs", ["thing/inside"], "in a folder");

		GitMergeTree merge = await repository.Git.MergeTreeAsync(repository.Folder, ours, theirs, Token);

		GitConflict conflict = Assert.Single(merge.Conflicts);
		Assert.Equal($"thing~{ours}", conflict.Path.Text);
		Assert.Null(conflict.Theirs);
		Assert.Equal([GitPath.FromText("thing"), conflict.Path], merge.NamesOf(conflict.Path).Order());
		Assert.Empty(merge.ConflictsInNoFile());
	}

	// The merge driver is a program of the repository's own; the one here leaves another running that keeps git's output open. git ends as if all were well, and what it printed after that could be missing.
	[Fact]
	public async Task MergeTreeAsync_WhenTheEndOfTheOutputIsNotReached_ThrowsInsteadOfTakingWhatArrived()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		Divergence sides = await Divergence.ConflictingAsync(repository, "feature", "file.txt");
		await File.WriteAllTextAsync(Path.Combine(repository.GitFolder, "info", "attributes"), "* merge=leaves-a-process\n", Token);
		await repository.RunGitAsync("config", "merge.leaves-a-process.driver", "(cd / && exec sleep 20) & exit 1");
		using ProcessRunner runner = new(TimeProvider.System);

		GitException failure = await Assert.ThrowsAsync<GitException>(() => new GitClient(runner).MergeTreeAsync(repository.Folder, sides.MainTip, sides.FeatureTip, Token));

		Assert.Contains("held its output open", failure.Message, StringComparison.Ordinal);
	}
}
