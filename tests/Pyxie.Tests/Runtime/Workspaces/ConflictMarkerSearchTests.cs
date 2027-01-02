using Pyxie.Runtime.Git;
using Pyxie.Runtime.Workspaces;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Workspaces;

/// <summary>Markers are found in the merge commit wherever they ended up, and lines that only look like markers are not taken for them, because the merge was started with markers of a length no such line has. Files are compared by git's own bytes and hashes, whatever their names are. The commits are made by git itself, so the names need not be ones the machine allows.</summary>
public sealed class ConflictMarkerSearchTests
{
	private const string Unresolved = "<<<<<<< HEAD\nours\n=======\ntheirs\n>>>>>>> main\n";

	// A file as git leaves it in a conflict, and a document that shows what that looks like. Because of the document, the markers are longer than usual.
	private const string Conflict = "first\n<<<<<<<< HEAD\nthe card's line of it\n========\nthe target's line of it\n>>>>>>>> 0123456789\nlast\n";
	private const string Guide = "A guide to git\n\nA file that conflicted looks like this:\n\n<<<<<<< HEAD\nmine\n=======\nyours\n>>>>>>> branch\n\nEdit it, and then add it.\n";

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	private static async Task<IReadOnlyList<string>> SearchAsync(TempGitRepository repository)
	{
		string ours = await repository.GetHashAsync("ours");
		string theirs = await repository.GetHashAsync("theirs");
		GitMergeTree merge = await repository.Git.MergeTreeAsync(repository.Folder, ours, theirs, Token);
		Assert.False(merge.IsClean, "The sides must conflict for a search to have a reason.");

		return [.. (await ConflictMarkerSearch.FindAsync(repository.Git, repository.Folder, merge, ours, theirs, await repository.GetHashAsync("resolution"), Token)).Select(marker => marker.Path.ToString())];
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

	// Both sides change the one line of file, and existing and guide stand in both.
	[Theory]
	[InlineData("where it was", "file = {conflict}", "file")]
	[InlineData("under a new name", "- file; moved = {conflict}", "moved")]
	[InlineData("over a file that was there", "- file; existing = {conflict}", "existing")]
	[InlineData("at the end of a file that was there", "- file; existing = An existing file\nwith text.\n{conflict}", "existing")]
	[InlineData("under a new name with something else in its place", "file = both\n; moved = {conflict}", "moved")]
	[InlineData("in two files", "file = {conflict}; existing = {conflict}", "existing, file")]
	[InlineData("under a new name when the guide is gone", "- file; - guide; moved = {conflict}", "moved")]
	[InlineData("in place of the guide", "- file; guide = {conflict}", "guide")]
	[InlineData("at the end of the guide", "- file; guide = {guide}{conflict}", "guide")]
	[InlineData("at the end of the guide under a new name", "- file; - guide; docs/guide = {guide}{conflict}", "docs/guide")]
	[InlineData("only the line that opens it", "- file; - guide; moved = first\n<<<<<<<< HEAD\nthe card's line of it\nlast\n", "moved")]
	[InlineData("only the line between the sides", "- file; moved = first\nthe card's line of it\n========\nthe target's line of it\nlast\n", "moved")]
	[InlineData("only the line between the sides, with the target's side gone", "- file; moved = first\nthe card's line of it\n========\nlast\n", "moved")]
	[InlineData("only the line between the sides, with both sides gone", "- file; moved = first\n========\nlast\n", "moved")]
	[InlineData("only the line that opens it, in a merge the agent made by itself", "file = first\n<<<<<<< ours\nlast\n", "file")]
	[InlineData("only the line between the sides, where it was", "file = the card's line of it\n========\nand more\n", "file")]
	[InlineData("with short markers", "file = first\n<<<<< HEAD\nours\n=====\ntheirs\n>>>>> main\nlast\n", "file")]
	[InlineData("with short markers in another file", "- file; existing = <<< HEAD\nours\n===\ntheirs\n>>> main\n", "existing")]
	public async Task FindAsync_ForMarkersLeftAnywhere_FindsThem(string where, string resolution, string expected)
	{
		Assert.Equal((where, expected), (where, await ResolveAsync(resolution)));
	}

	[Theory]
	[InlineData("resolved", "file = both\n")]
	[InlineData("a heading in another file", "file = both\n; existing = Changes\n=======\n\ntext\n")]
	[InlineData("longer headings", "file = Release notes\n=============\n\nboth\n; existing = What changed\n============\n\ntext\n")]
	[InlineData("a heading in a new file", "- file; notes = Changes\n=======\n\ntext\n")]
	[InlineData("the guide moved", "file = both\n; - guide; docs/guide = {guide}")]
	[InlineData("the guide moved and went on", "file = both\n; - guide; docs/guide = A better {guide}That is all.\n")]
	[InlineData("the guide became part of another file", "file = both\n; - guide; existing = An existing file\nwith text.\n{guide}")]
	[InlineData("the guide was copied into the file that conflicted", "file = both\n{guide}")]
	[InlineData("the guide changed around its example", "file = both\n; guide = Another guide to git\n\n<<<<<<< HEAD\nmine\n=======\nyours\n>>>>>>> branch\n\nThe end.\n")]
	[InlineData("signs that are no conflict", "file = both\n; existing = <<\n==\n>>\n> a\n=\n> b\n")]
	public async Task FindAsync_ForLinesThatAParentHadOrThatAreNoMarkers_FindsNothing(string what, string resolution)
	{
		Assert.Equal((what, string.Empty), (what, await ResolveAsync(resolution)));
	}

	// The file shows an example of its own, which is gone, and git's markers are left with the same first line.
	[Fact]
	public async Task FindAsync_ForAFileThatHadAnExampleBefore_TellsItFromWhatGitWrote()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.CommitPathsAsync(TempGitRepository.MainBranch, ["file"], $"{Guide}base\n");
		await repository.CommitPathsAsync("ours", ["file"], $"{Guide}the card's line of it\n");
		await repository.CommitPathsAsync("theirs", ["file"], $"{Guide}the target's line of it\n");
		await repository.CommitPathsAsync("resolution", ["file"], $"{Guide}both\n");
		Assert.Empty(await SearchAsync(repository));

		await repository.CommitPathsAsync("resolution", ["file"], Guide + Conflict);
		Assert.Equal(["file"], await SearchAsync(repository));

		await repository.CommitPathsAsync("resolution", ["file"], Conflict);
		Assert.Equal(["file"], await SearchAsync(repository));
	}

	// The underline of a heading is the same line as the one git usually puts between the sides, so git's is longer here.
	[Theory]
	[InlineData("Release notes of the card\n========\nRelease notes of the target\n=======\n\ntext\n", "file")]
	[InlineData("Release notes of the card\n========\n=======\n\ntext\n", "file")]
	[InlineData("Release notes of the card\n=======\n\ntext\n", "")]
	[InlineData("Release notes of both\n=======\n\ntext\n", "")]
	public async Task FindAsync_ForAConflictInAHeading_TellsTheUnderlineFromTheSeparator(string resolution, string expected)
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.CommitPathsAsync(TempGitRepository.MainBranch, ["file"], "Release notes\n=======\n\ntext\n");
		await repository.CommitPathsAsync("ours", ["file"], "Release notes of the card\n=======\n\ntext\n");
		await repository.CommitPathsAsync("theirs", ["file"], "Release notes of the target\n=======\n\ntext\n");
		await repository.CommitPathsAsync("resolution", ["file"], resolution);

		Assert.Equal(expected, string.Join(", ", await SearchAsync(repository)));
	}

	// Each side adds an entry with a heading of its own at the same place.
	[Theory]
	[InlineData("v1.12.2\n=======\n- of the card\n========\n\n", "file")]
	[InlineData("========\nv1.12.5\n=======\n- of the target\n\n", "file")]
	[InlineData("v1.12.5\n=======\n- of the target\n\nv1.12.2\n=======\n- of the card\n\n", "")]
	[InlineData("v1.12.5\n=======\n- of both\n\n", "")]
	public async Task FindAsync_ForAConflictBetweenHeadings_FindsOnlyTheSeparator(string resolution, string expected)
	{
		const string earlier = "v1.10.0\n=======\n- the first release\n";
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.CommitPathsAsync(TempGitRepository.MainBranch, ["file"], earlier);
		await repository.CommitPathsAsync("ours", ["file"], $"v1.12.2\n=======\n- of the card\n\n{earlier}");
		await repository.CommitPathsAsync("theirs", ["file"], $"v1.12.5\n=======\n- of the target\n\n{earlier}");
		await repository.CommitPathsAsync("resolution", ["file"], resolution + earlier);

		Assert.Equal(expected, string.Join(", ", await SearchAsync(repository)));
	}

	// A machine can be set up to print colors, context, or other additions whoever reads them.
	[Theory]
	[InlineData("color.grep", "always")]
	[InlineData("color.diff", "always")]
	[InlineData("grep.lineNumber", "true")]
	[InlineData("grep.column", "true")]
	[InlineData("grep.patternType", "perl")]
	[InlineData("diff.orderFile", "missing")]
	public async Task FindAsync_WithGitSetUpToPrintSomethingElse_FindsTheSame(string setting, string value)
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.RunGitAsync("config", setting, value);
		await repository.CommitPathsAsync(TempGitRepository.MainBranch, ["guide"], Guide);
		await repository.CommitPathsAsync("ours", ["file"], "ours");
		await repository.CommitPathsAsync("theirs", ["file"], "theirs");
		await repository.CommitPathsAsync("resolution", ["file"], "both");
		await repository.CommitPathsAsync("resolution", ["another"], Guide);
		Assert.Empty(await SearchAsync(repository));

		await repository.CommitPathsAsync("resolution", ["file"], "both\n>>>>>>>> 0123456789");

		Assert.Equal(["file"], await SearchAsync(repository));
	}

	// What an agent writes decides how much there is to look at, so the time must not grow faster than that.
	[Fact(Timeout = 60_000)]
	public async Task FindAsync_ForManyLinesLikeMarkers_TakesNoLongerForEach()
	{
		string signs = string.Concat(Enumerable.Repeat("<<<<<<<\n=======\n\n", 100_000));
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.CommitPathsAsync(TempGitRepository.MainBranch, ["signs"], $"{signs}x");
		await repository.CommitPathsAsync("ours", ["file"], "ours");
		await repository.CommitPathsAsync("theirs", ["file"], "theirs");
		await repository.CommitPathsAsync("resolution", ["file"], "both");
		await repository.CommitPathsAsync("resolution", ["moved"], $"{signs}y");

		Assert.Empty(await SearchAsync(repository));
	}

	// git takes the heading from one side and the line under it from the other, and only the end conflicts.
	[Fact]
	public async Task FindAsync_ForAHeadingGitPutTogetherFromBothSides_TakesItForAHeading()
	{
		static string Notes(string title, string first, string last) => $"{title}\n=======\n{first}\nsome\nmore\ntext\n{last}\n";
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.CommitPathsAsync(TempGitRepository.MainBranch, ["file"], Notes("Title", "first", "last"));
		await repository.CommitPathsAsync("ours", ["file"], Notes("The card's title", "first", "the card's"));
		await repository.CommitPathsAsync("theirs", ["file"], Notes("Title", "the target's first line", "the target's"));
		await repository.CommitPathsAsync("resolution", ["file"], Notes("The card's title", "the target's first line", "both"));

		Assert.Empty(await SearchAsync(repository));
	}

	private static async Task<string> ResolveAsync(string resolution)
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		await repository.CommitChangesAsync(TempGitRepository.MainBranch, $"file = first\nthe line of it\nlast\n; existing = An existing file\nwith text.\n; guide = {Guide}");
		await repository.CommitChangesAsync("ours", "file = first\nthe card's line of it\nlast\n");
		await repository.CommitChangesAsync("theirs", "file = first\nthe target's line of it\nlast\n");
		await repository.CommitChangesAsync("resolution", resolution.Replace("{conflict}", Conflict, StringComparison.Ordinal).Replace("{guide}", Guide, StringComparison.Ordinal));

		return string.Join(", ", await SearchAsync(repository));
	}
}
