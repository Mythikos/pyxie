using System.Globalization;

using Pyxie.Runtime.Git;
using Pyxie.Runtime.Processes;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Git;

/// <summary>Pyxie decides on what it parses from git, so a list with its middle missing must never pass for a whole one: a command that prints more than the client reads fails. Only what people read, a diff, is shortened, and says so.</summary>
public sealed class GitClientOutputLimitTests
{
	// Enough for a hash, a date, and a name or two, and far less than the lists below.
	private const int SmallLimit = 400;

	private static readonly string[] s_files = [.. Enumerable.Range(0, 60).Select(number => string.Create(CultureInfo.InvariantCulture, $"file-with-a-long-name-{number:D2}.txt"))];

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	private static async Task AssertTooMuchAsync(Func<Task> read)
	{
		GitException failure = await Assert.ThrowsAsync<GitException>(read);

		Assert.Contains("printed more than Pyxie can read", failure.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task MergeTreeAsync_WithMoreConflictedFilesThanPyxieReads_ThrowsInsteadOfNamingSomeOfThem()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		Divergence sides = await Divergence.ConflictingAsync(repository, "feature", s_files);
		using ProcessRunner runner = new(TimeProvider.System);

		await AssertTooMuchAsync(() => new GitClient(runner, SmallLimit).MergeTreeAsync(repository.Folder, sides.MainTip, sides.FeatureTip, Token));

		GitMergeTree whole = await repository.Git.MergeTreeAsync(repository.Folder, sides.MainTip, sides.FeatureTip, Token);
		Assert.Equal(s_files, whole.Conflicts.Select(conflict => conflict.Path.Text));
	}

	[Fact]
	public async Task ListTreeAsync_WithMoreEntriesThanPyxieReads_Throws()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string commit = await repository.CommitPathsAsync("files", s_files, "x");
		using ProcessRunner runner = new(TimeProvider.System);

		await AssertTooMuchAsync(() => new GitClient(runner, SmallLimit).ListTreeAsync(repository.Folder, commit, string.Empty, Token));
	}

	[Fact]
	public async Task ListBranchesAsync_WithMoreBranchesThanPyxieReads_Throws()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		for (int number = 0; number < 10; number++)
		{
			await repository.CreateBranchAsync(string.Create(CultureInfo.InvariantCulture, $"branch-{number}"));
		}

		using ProcessRunner runner = new(TimeProvider.System);

		await AssertTooMuchAsync(() => new GitClient(runner, SmallLimit).ListBranchesAsync(repository.Folder, Token));
	}

	[Fact]
	public async Task LogAsync_WithMoreCommitsThanPyxieReads_Throws()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.CommitFileAsync("long.txt", "content", new string('s', SmallLimit));
		using ProcessRunner runner = new(TimeProvider.System);
		GitClient git = new(runner, SmallLimit);

		await AssertTooMuchAsync(() => git.LogAsync(repository.Folder, "main", 0, 10, Token));
		await AssertTooMuchAsync(() => git.LogFirstParentAsync(repository.Folder, "main", 0, 10, Token));
	}

	[Fact]
	public async Task GetCommitAsync_WithMoreChangedFilesThanPyxieReads_Throws()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string commit = await repository.CommitPathsAsync("files", s_files, "x");
		using ProcessRunner runner = new(TimeProvider.System);

		await AssertTooMuchAsync(() => new GitClient(runner, SmallLimit).GetCommitAsync(repository.Folder, commit, 100_000, Token));
	}

	[Fact]
	public async Task GetCommitAsync_WithALongerMessageThanPyxieReads_Throws()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string commit = await repository.CommitFileAsync("long.txt", "content", $"Subject\n\n{new string('m', SmallLimit)}");
		using ProcessRunner runner = new(TimeProvider.System);

		await AssertTooMuchAsync(() => new GitClient(runner, SmallLimit).GetCommitAsync(repository.Folder, commit, 100_000, Token));
	}

	[Fact]
	public async Task GetCommitAsync_WithALongerDiffThanAskedFor_ShortensTheDiffAndKeepsTheRestWhole()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string commit = await repository.CommitPathsAsync("files", s_files, "x");

		GitCommitDetail? detail = await repository.Git.GetCommitAsync(repository.Folder, commit, SmallLimit, Token);

		Assert.NotNull(detail);
		Assert.Contains("[truncated: ", detail.Patch, StringComparison.Ordinal);
		Assert.Equal(s_files, detail.Files.Select(file => file.Path));
	}

	[Fact]
	public async Task ReadFileAsync_ReadsAFileUpToTheSizeItsCallerAllows()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string text = new('t', SmallLimit * 3);
		string commit = await repository.CommitFileAsync("text.txt", text);
		using ProcessRunner runner = new(TimeProvider.System);

		GitFileContent? file = await new GitClient(runner, SmallLimit).ReadFileAsync(repository.Folder, commit, "text.txt", text.Length, Token);

		Assert.Equal(text, file?.Text);
	}
}
