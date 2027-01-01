using Pyxie.Runtime.Git;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Git;

/// <summary>A path is looked up folder by folder in a commit's own trees, so only what is at exactly that path is found.</summary>
public sealed class GitTreesTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact]
	public async Task FindAsync_FindsFilesFoldersAndLinksAtExactlyTheirPath()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.CommitPathsAsync("files", ["a/b/file.txt", "A/other.txt", @"a/line\rbreak"], "content");
		string commit = await repository.CommitPathsAsync("files", ["a/link"], "b", TempGitRepository.LinkMode);
		await using GitObjectReader objects = repository.Git.OpenObjects(repository.Folder);
		GitTrees trees = new(objects);

		Assert.Equal(new GitObject("100644", await repository.GetHashAsync($"{commit}:a/b/file.txt")), await FindAsync("a/b/file.txt"));
		Assert.Equal(new GitObject("040000", await repository.GetHashAsync($"{commit}:a/b")), await FindAsync("a/b"));
		Assert.Equal((false, false), (await FindAsync("a/link") is { IsFile: true }, await FindAsync("a/link") is null));
		Assert.NotNull(await FindAsync("a/line\rbreak"));
		Assert.Null(await FindAsync("a/line\nbreak"));
		Assert.Null(await FindAsync("A/b/file.txt"));
		Assert.Null(await FindAsync("a/link/file.txt"));
		Assert.Null(await FindAsync("a/b/file.txt/inside"));
		Assert.Null(await FindAsync("missing/file.txt"));

		Task<GitObject?> FindAsync(string path)
		{
			return trees.FindAsync(commit, GitPath.FromText(path), Token);
		}
	}

	[Fact]
	public async Task EnterAsync_KnowsTheFoldersAboveAndEntersNoLink()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string commit = await repository.CommitChangesAsync("files", "a/b/file.txt = text; link -> a");
		await using GitObjectReader objects = repository.Git.OpenObjects(repository.Folder);
		GitTrees trees = new(objects);

		GitFolder folder = await trees.EnterAsync(commit, GitPath.FromText("a/b").Split(), Token);

		Assert.Equal((GitPath.FromText("a/b"), await repository.GetHashAsync($"{commit}:a/b")), (folder.Path, folder.Tree));
		Assert.Equal((GitPath.FromText("a"), default(GitPath)), (folder.Parent?.Path, folder.Parent?.Parent?.Path));
		Assert.Null(folder.Parent?.Parent?.Parent);
		await Assert.ThrowsAsync<GitException>(() => trees.EnterAsync(commit, GitPath.FromText("link/b").Split(), Token));
	}

	[Fact]
	public async Task FindAsync_InACommitThatIsNotThere_Throws()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await using GitObjectReader objects = repository.Git.OpenObjects(repository.Folder);

		await Assert.ThrowsAsync<GitException>(() => new GitTrees(objects).FindAsync(new string('1', 40), GitPath.FromText("README.md"), Token));
	}
}
