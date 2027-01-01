using Pyxie.Runtime.Git;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Git;

/// <summary>A link is followed in a commit's own trees the way Linux follows it in a checkout, so a bare repository would do, on every machine.</summary>
public sealed class GitLinksTests
{
	private const string Files = "a/file.txt = a/file.txt; b/c/inside.txt = b/c/inside.txt; b/d.txt = b/d.txt; d.txt = d.txt; a/tofile -> file.txt; a/toc -> ../b/c; a/circle -> ./round; a/round -> circle; a/module @; a/broken -> gone; a/p\\rq = a/p\\rq";

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Theory]
	[InlineData("file.txt", "a/file.txt")]
	[InlineData("./file.txt", "a/file.txt")]
	[InlineData("../b", "b/")]
	[InlineData("../b/", "b/")]
	[InlineData("..//b/./c/../d.txt", "b/d.txt")]
	[InlineData("..", "/")]
	[InlineData(".", "a/")]
	[InlineData("tofile", "a/file.txt")]
	[InlineData("toc", "b/c/")]
	[InlineData("toc/inside.txt", "b/c/inside.txt")]
	[InlineData("toc/../d.txt", "b/d.txt")]
	[InlineData("toc/../../a/toc/..", "b/")]
	[InlineData("p\rq", "a/p\\rq")]
	[InlineData("p\nq", null)]
	[InlineData("gone", null)]
	[InlineData("File.txt", null)]
	[InlineData("gone/../file.txt", null)]
	[InlineData("broken", null)]
	[InlineData("file.txt/", null)]
	[InlineData("file.txt/.", null)]
	[InlineData("file.txt/..", null)]
	[InlineData("tofile/", null)]
	[InlineData("../..", null)]
	[InlineData("../../repo/a/file.txt", null)]
	[InlineData("/a/file.txt", null)]
	[InlineData("", null)]
	[InlineData("circle", null)]
	[InlineData("module", null)]
	[InlineData("module/..", null)]
	[InlineData("a\0b", null)]
	public async Task FollowAsync_LeadsToWhatACheckoutHasThere(string text, string? expected)
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.CommitChangesAsync("links", Files);

		GitLinkDestination? destination = await FollowAsync(repository, await repository.CommitPathsAsync("links", ["a/link"], text, TempGitRepository.LinkMode));

		string? found = destination switch
		{
			{ File: GitObject file } => await repository.RunGitAsync("cat-file", "blob", file.Id),
			{ Folder: GitFolder folder } => $"{folder.Path}/",
			_ => null,
		};
		Assert.Equal(expected, found);
	}

	// Linux opens a path through 40 links and refuses one more.
	[Theory]
	[InlineData(39, 0, true)]
	[InlineData(40, 0, false)]
	[InlineData(0, 39, true)]
	[InlineData(0, 40, false)]
	public async Task FollowAsync_GivesUpWhereLinuxDoes(int between, int before, bool arrives)
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string commit = await repository.CommitChangesAsync("links", string.Join("; ", Enumerable.Range(0, between).Select(number => $"a/{number} -> {(number == between - 1 ? "file.txt" : number + 1)}").Append("a/file.txt = text").Append($"a/link -> {(between == 0 ? "file.txt" : "0")}")));

		GitLinkDestination? destination = await FollowAsync(repository, commit, before);

		Assert.Equal(arrives ? 40 : null, destination?.LinksFollowed);
	}

	[Fact]
	public async Task FollowAsync_ForALinkLongerThanAPathCanBe_LeadsNowhere()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.CommitChangesAsync("links", Files);

		Assert.NotNull(await FollowAsync(repository, await repository.CommitPathsAsync("links", ["a/link"], $"{string.Concat(Enumerable.Repeat("./", 2043))}file.txt", TempGitRepository.LinkMode)));
		Assert.Null(await FollowAsync(repository, await repository.CommitPathsAsync("links", ["a/link"], $"{string.Concat(Enumerable.Repeat("./", 2044))}file.txt", TempGitRepository.LinkMode)));
	}

	private static async Task<GitLinkDestination?> FollowAsync(TempGitRepository repository, string commit, int linksFollowed = 0)
	{
		await using GitObjectReader objects = repository.Git.OpenObjects(repository.Folder);
		GitTrees trees = new(objects);
		GitFolder folder = await trees.EnterAsync(commit, [GitPath.FromText("a")], Token);
		GitObject? link = await trees.FindAsync(commit, GitPath.FromText("a/link"), Token);
		Assert.True(link is { IsLink: true });

		return await new GitLinks(objects, trees).FollowAsync(folder, link, linksFollowed, Token);
	}
}
