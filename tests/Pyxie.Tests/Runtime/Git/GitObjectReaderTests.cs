using System.Text;

using Pyxie.Runtime.Git;
using Pyxie.Runtime.Processes;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Git;

/// <summary>One git process gives tree after tree and content after content, byte for byte, and one that is missing or too large does not get in the way of the next.</summary>
public sealed class GitObjectReaderTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	private static GitPath Path(string bytes)
	{
		return new GitPath(Encoding.Latin1.GetBytes(bytes));
	}

	[Fact]
	public async Task ReadTreeAsync_ListsEveryNameWithTheModeGitPrints()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string commit = await repository.CommitChangesAsync("files", "p\\none = a; p\\rone x= b; p\\377 -> a; p\\376 @; folder\\r/inside = c");
		await using GitObjectReader objects = repository.Git.OpenObjects(repository.Folder);

		IReadOnlyDictionary<GitPath, GitObject> entries = await objects.ReadTreeAsync(commit, Token);

		Assert.Equal(
			[("README.md", "100644"), ("\"folder\\r\"", "040000"), ("\"p\\376\"", "160000"), ("\"p\\377\"", "120000"), ("\"p\\none\"", "100644"), ("\"p\\rone\"", "100755")],
			entries.OrderBy(entry => entry.Key.ToString().Trim('"'), StringComparer.Ordinal).Select(entry => (entry.Key.ToString(), entry.Value.Mode)));
		Assert.Equal(await repository.GetHashAsync($"{commit}:README.md"), entries[Path("README.md")].Id);
		Assert.Equal(Path("inside"), Assert.Single(await objects.ReadTreeAsync(entries[Path("folder\r")].Id, Token)).Key);
	}

	[Fact]
	public async Task ReadBlobAsync_ReadsTheContentByteForByteUpToItsLimit()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string commit = await repository.CommitPathsAsync("files", ["lines.txt"], "one\r\ntwo\rthree\n\n");
		string blob = await repository.GetHashAsync($"{commit}:lines.txt");
		byte[] expected = Encoding.UTF8.GetBytes("one\r\ntwo\rthree\n\n");
		await using GitObjectReader objects = repository.Git.OpenObjects(repository.Folder);

		Assert.Null(await objects.ReadBlobAsync(blob, expected.Length - 1, Token));
		Assert.Equal(expected, (await objects.ReadBlobAsync(blob, expected.Length, Token))?.ToArray());
	}

	[Fact]
	public async Task Reads_AfterOneThatFailed_GoOn()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string commit = await repository.CommitPathsAsync("files", ["empty.txt"], string.Empty);
		await repository.CommitPathsAsync("files", ["long.txt"], new string('x', 300_000));
		string longBlob = await repository.GetHashAsync("files:long.txt");
		string emptyBlob = await repository.GetHashAsync($"{commit}:empty.txt");
		await using GitObjectReader objects = repository.Git.OpenObjects(repository.Folder);

		await Assert.ThrowsAsync<GitException>(() => objects.ReadTreeAsync(new string('1', 40), Token));
		await Assert.ThrowsAsync<GitException>(() => objects.ReadBlobAsync(new string('1', 40), 100, Token));
		await Assert.ThrowsAsync<GitException>(() => objects.ReadBlobAsync(commit, 100, Token));
		await Assert.ThrowsAsync<GitException>(() => objects.ReadTreeAsync(longBlob, Token));
		await Assert.ThrowsAsync<ArgumentException>(() => objects.ReadBlobAsync($"{longBlob}\ninfo {longBlob}", 100, Token));

		Assert.Equal(300_000, (await objects.ReadBlobAsync(longBlob, 300_000, Token))?.Length);
		Assert.Equal(0, (await objects.ReadBlobAsync(emptyBlob, 0, Token))?.Length);
		Assert.Equal(3, (await objects.ReadTreeAsync(await repository.GetHashAsync("files"), Token)).Count);
	}

	[Fact]
	public async Task ReadTreeAsync_ForATreeLargerThanItsLimit_Throws()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		using ProcessRunner runner = new(TimeProvider.System);
		await using GitObjectReader objects = new GitClient(runner, maxParsedOutputLength: 10).OpenObjects(repository.Folder);

		GitException exception = await Assert.ThrowsAsync<GitException>(async () => await objects.ReadTreeAsync(await repository.GetHashAsync("HEAD"), Token));

		Assert.Contains("more entries than Pyxie can read", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Read_InAFolderThatIsNoRepository_SaysWhatGitSaid()
	{
		await using ScratchFolder scratch = ScratchFolder.Create();
		using ProcessRunner runner = new(TimeProvider.System);
		await using GitObjectReader objects = new GitClient(runner).OpenObjects(scratch.Folder);

		GitException exception = await Assert.ThrowsAsync<GitException>(() => objects.ReadTreeAsync(new string('1', 40), Token));

		Assert.StartsWith("git cat-file failed: it ended.", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Read_WhenCancelled_Throws()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string commit = await repository.GetHashAsync("HEAD");
		await using GitObjectReader objects = repository.Git.OpenObjects(repository.Folder);
		using CancellationTokenSource cancelled = new();
		await cancelled.CancelAsync();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => objects.ReadTreeAsync(commit, cancelled.Token));
	}
}
