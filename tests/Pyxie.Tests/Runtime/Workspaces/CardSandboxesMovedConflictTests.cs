using System.Globalization;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Runtime.Sandboxes;
using Pyxie.Runtime.Workspaces;
using Pyxie.Tests.Runtime.Git;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Workspaces;

/// <summary>Conflicts in files that one side or both moved: git reports them under a name that a parent of the merge may not have, or under one it made up because a folder is in the way. The markers left in such a file are found whatever it is called, and a line that stood in the file before the merge is known from the name it had there.</summary>
public sealed class CardSandboxesMovedConflictTests
{
	private static readonly AgentSnapshot s_merger = new("Merger", HarnessKind.Other, "merger", "--resolve", AgentAuthentication.None);

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	// Long enough for git to recognize the file when it moved and its first line changed.
	private static string Body(string firstLine)
	{
		return string.Join('\n', Enumerable.Range(1, 12).Select(line => string.Create(CultureInfo.InvariantCulture, $"line {line}")).Prepend(firstLine));
	}

	// Both sides start from a.txt; each says what it makes of it.
	private static async Task<CardSandboxRig> ConflictAsync(TempGitRepository source, Func<string, Func<string[], Task>, Task> changeCard, Func<string, Func<string[], Task>, Task> changeTarget, ISandboxSignIns? signIns = null)
	{
		await source.CommitFileAsync("a.txt", Body("first"));
		CardSandboxRig rig = await CardSandboxRig.CreateAsync(source, signIns: signIns);
		try
		{
			await using (CardSandbox work = await rig.OpenAsync(1, 1, RoundKind.Work))
			{
				string worker = CardSandboxRig.HostPath(work);
				await changeCard(worker, arguments => rig.RunGitInAsync(worker, arguments));
				Assert.Null(await rig.Cards.CommitAsync(work, "The card's work", Token));
				Assert.Null(await rig.Cards.TakeBackAsync(rig.Context, work, Token));
			}

			await using ClonedRepository person = await ClonedRepository.CreateAsync(rig.Hub);
			await person.RunGitAsync("checkout", "--quiet", "-B", "main", "origin/main");
			await changeTarget(person.Folder, arguments => person.RunGitAsync(arguments));
			await person.RunGitAsync("add", "--all");
			await person.RunGitAsync("commit", "--quiet", "--message", "The target's work");
			await person.PushAsync("main");

			return rig;
		}
		catch
		{
			await rig.DisposeAsync();

			throw;
		}
	}

	private static async Task<string?> TakeBackAsync(CardSandboxRig rig, Func<string, Task> resolve)
	{
		await using CardSandbox card = await rig.OpenAsync(1, 2, RoundKind.Resolve, s_merger);
		await resolve(CardSandboxRig.HostPath(card));
		Assert.Null(await rig.Cards.CommitAsync(card, $"Merge main into {card.Branch}", Token));

		return await rig.Cards.TakeBackResolutionAsync(rig.Context, card, Token);
	}

	private static Func<string, Func<string[], Task>, Task> MoveTo(string path, string firstLine)
	{
		return async (folder, git) =>
		{
			Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, path)) ?? folder);
			await git(["mv", "a.txt", path]);
			await CardSandboxRig.WriteAsync(folder, path, Body(firstLine));
		};
	}

	private static Func<string, Func<string[], Task>, Task> Edit(string firstLine)
	{
		return (folder, _) => CardSandboxRig.WriteAsync(folder, "a.txt", Body(firstLine));
	}

	[Fact]
	public async Task TakeBackResolutionAsync_WhenOneSideMovedTheFileAndTheOtherEditedIt_FindsTheMarkersUnderItsNewName()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using CardSandboxRig rig = await ConflictAsync(source, MoveTo("moved.txt", "the card's"), Edit("the target's"));

		Assert.Equal("Conflict markers are left in: moved.txt:1.", await TakeBackAsync(rig, _ => Task.CompletedTask));
		Assert.Null(await TakeBackAsync(rig, folder => CardSandboxRig.WriteAsync(folder, "moved.txt", Body("both"))));
	}

	[Fact]
	public async Task TakeBackResolutionAsync_WhenTheLineThatLooksLikeAMarkerIsInTheVersionThatWasNotMoved_AcceptsTheResolution()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using CardSandboxRig rig = await ConflictAsync(source, MoveTo("moved.txt", "the card's"), Edit("the target's\n======="));

		Assert.Null(await TakeBackAsync(rig, folder => CardSandboxRig.WriteAsync(folder, "moved.txt", Body("both\n======="))));
	}

	[Fact]
	public async Task TakeBackResolutionAsync_WhenBothSidesMovedTheFileDifferently_FindsTheMarkersUnderEitherName()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using CardSandboxRig rig = await ConflictAsync(source, MoveTo("one.txt", "the card's"), MoveTo("two.txt", "the target's\n======="));

		Assert.Equal("Conflict markers are left in: one.txt:1, two.txt:1.", await TakeBackAsync(rig, _ => Task.CompletedTask));
		Assert.Equal("Conflict markers are left in: two.txt:1.", await TakeBackAsync(rig, folder => CardSandboxRig.WriteAsync(folder, "one.txt", Body("both"))));
		Assert.Null(await TakeBackAsync(rig, async folder =>
		{
			File.Delete(Path.Combine(folder, "two.txt"));
			await CardSandboxRig.WriteAsync(folder, "one.txt", Body("both\n======="));
		}));
	}

	[Fact]
	public async Task TakeBackResolutionAsync_WhenOneSideMovedTheFolderAndTheOtherEditedInIt_FindsTheMarkersWhereTheFileWent()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await source.CommitFileAsync("old/b.txt", Body("first"));
		await using CardSandboxRig rig = await ConflictAsync(
			source,
			async (folder, git) =>
			{
				await git(["mv", "old", "new"]);
				await CardSandboxRig.WriteAsync(folder, "new/b.txt", Body("the card's"));
				await CardSandboxRig.WriteAsync(folder, "new/added.txt", "the card's");
			},
			async (folder, _) =>
			{
				await CardSandboxRig.WriteAsync(folder, "old/b.txt", Body("the target's"));
				await CardSandboxRig.WriteAsync(folder, "old/added.txt", "the target's");
			});

		Assert.Equal("Conflict markers are left in: new/added.txt:1, new/b.txt:1.", await TakeBackAsync(rig, _ => Task.CompletedTask));
	}

	// The sandbox's git calls the card's side HEAD in the name it makes up, and the hub's calls it by its commit.
	[Fact]
	public async Task TakeBackResolutionAsync_WhenAFolderIsInTheWayOfTheFile_FindsTheMarkersUnderTheNameGitMadeUp()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using CardSandboxRig rig = await ConflictAsync(
			source,
			MoveTo("thing", "the card's"),
			async (folder, git) =>
			{
				await Edit("the target's")(folder, git);
				await CardSandboxRig.WriteAsync(folder, "thing/inside.txt", "the target's");
			});

		Assert.Equal("Conflict markers are left in: thing~HEAD:1.", await TakeBackAsync(rig, _ => Task.CompletedTask));
		Assert.Equal("Conflict markers are left in: thing.txt:1.", await TakeBackAsync(rig, folder =>
		{
			File.Move(Path.Combine(folder, "thing~HEAD"), Path.Combine(folder, "thing.txt"));

			return Task.CompletedTask;
		}));
		Assert.Null(await TakeBackAsync(rig, async folder =>
		{
			File.Delete(Path.Combine(folder, "thing~HEAD"));
			await CardSandboxRig.WriteAsync(folder, "thing.txt", $"Title\n=======\n{Body("both")}");
		}));
	}

	// Two files come to one name, and each has a conflict of its own. git merges each by itself, markers and all, before it merges the two, so the contents it then compares are nobody's.
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task TakeBackResolutionAsync_WhenTwoFilesCameToOneName_FindsTheMarkersOfTheMergesWithin(bool targetMovedToo)
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await source.CommitFileAsync("b.txt", $"other {Body("first").ReplaceLineEndings("\nother ")}");
		await using CardSandboxRig rig = await ConflictAsync(
			source,
			async (folder, git) =>
			{
				await MoveTo("c.txt", "the card's")(folder, git);
				await CardSandboxRig.WriteAsync(folder, "b.txt", $"other {Body("the card's").ReplaceLineEndings("\nother ")}");
			},
			async (folder, git) =>
			{
				if (targetMovedToo)
				{
					await git(["mv", "b.txt", "c.txt"]);
				}

				await CardSandboxRig.WriteAsync(folder, "c.txt", $"other {Body("the target's").ReplaceLineEndings("\nother ")}");
				await Edit("the target's")(folder, git);
			});

		Assert.Equal("Conflict markers are left in: c.txt:3.", await TakeBackAsync(rig, async folder =>
		{
			File.Delete(Path.Combine(folder, "b.txt"));
			string[] lines = await File.ReadAllLinesAsync(Path.Combine(folder, "c.txt"), Token);
			string[] left = [.. lines.Where(line => line.StartsWith(">>>>>>>>", StringComparison.Ordinal))];
			Assert.NotEmpty(left);
			await File.WriteAllLinesAsync(Path.Combine(folder, "c.txt"), [.. lines.Where(line => left.Contains(line) || ConflictMarkers.LengthOf(line) < ConflictMarkers.Length)], Token);
		}));
		Assert.Null(await TakeBackAsync(rig, folder =>
		{
			File.Delete(Path.Combine(folder, "b.txt"));

			return CardSandboxRig.WriteAsync(folder, "c.txt", Body("both"));
		}));
	}

	// The file that conflicted is gone, which is right, and another one, which is about git, was moved on the way.
	[Fact]
	public async Task TakeBackResolutionAsync_WhenItAlsoMovedAFileThatHadLinesLikeMarkers_AcceptsTheResolution()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await source.CommitFileAsync("docs/git.md", Body("<<<<<<< HEAD"));
		await using CardSandboxRig rig = await ConflictAsync(source, Edit("the card's"), (_, git) => git(["rm", "--quiet", "--force", "a.txt"]));

		Assert.Equal("Conflict markers are left in: kept.txt:1.", await TakeBackAsync(rig, async folder =>
		{
			File.Delete(Path.Combine(folder, "a.txt"));
			await CardSandboxRig.WriteAsync(folder, "kept.txt", Body("<<<<<<< HEAD:a.txt"));
		}));
		Assert.Null(await TakeBackAsync(rig, folder =>
		{
			File.Delete(Path.Combine(folder, "a.txt"));
			Directory.CreateDirectory(Path.Combine(folder, "guide"));
			File.Move(Path.Combine(folder, "docs", "git.md"), Path.Combine(folder, "guide", "git.md"));

			return Task.CompletedTask;
		}));
	}

	// git takes a file for binary only when there is a NUL near its start.
	[Theory]
	[InlineData(7_000, null)]
	[InlineData(9_000, "Conflict markers are left in: a.txt:1.")]
	public async Task TakeBackResolutionAsync_ForAFileWithANul_SearchesItWhenGitMergedItAsText(int textBefore, string? expected)
	{
		string tail = $"\n{new string('x', textBefore)}\n\0\n";
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using CardSandboxRig rig = await ConflictAsync(source, Edit($"the card's{tail}"), Edit($"the target's{tail}"));

		Assert.Equal(expected, await TakeBackAsync(rig, _ => Task.CompletedTask));
	}

	// Whatever length the repository asks for, git writes markers Pyxie knows, so one that is left alone is found too.
	[Theory]
	[InlineData(3)]
	[InlineData(5)]
	[InlineData(32)]
	public async Task TakeBackResolutionAsync_WhenTheRepositoryAsksForMarkersOfAnotherLength_FindsWhatIsLeftOfThem(int length)
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await source.CommitFileAsync(".gitattributes", string.Create(CultureInfo.InvariantCulture, $"* conflict-marker-size={length}\n"));
		await using CardSandboxRig rig = await ConflictAsync(source, Edit("the card's"), Edit("the target's"));

		Assert.Equal("Conflict markers are left in: a.txt:1.", await TakeBackAsync(rig, _ => Task.CompletedTask));
		Assert.Equal("Conflict markers are left in: a.txt:2.", await TakeBackAsync(rig, async folder =>
		{
			string[] lines = await File.ReadAllLinesAsync(Path.Combine(folder, "a.txt"), Token);
			Assert.Contains("<<<<<<< HEAD", lines);
			await File.WriteAllLinesAsync(Path.Combine(folder, "a.txt"), lines.Where(line => !line.StartsWith("<<<", StringComparison.Ordinal) && !line.StartsWith(">>>", StringComparison.Ordinal)), Token);
		}));
		Assert.Null(await TakeBackAsync(rig, folder => CardSandboxRig.WriteAsync(folder, "a.txt", Body("both"))));
	}

	// The repository has a heading underlined, and a guide with an example, both in the length git usually uses.
	[Fact]
	public async Task TakeBackResolutionAsync_WhenTheFilesHaveLinesLikeMarkers_StartsTheMergeWithMarkersNoneOfThemHas()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await source.CommitFileAsync("guide.md", "<<<<<<< HEAD\nmine\n=======\nyours\n>>>>>>> branch\n");
		await using CardSandboxRig rig = await ConflictAsync(source, Edit("v1.12.2\n==========\n- of the card\n"), Edit("v1.12.5\n==========\n- of the target\n"));

		Assert.Equal("Conflict markers are left in: a.txt:4.", await TakeBackAsync(rig, async folder =>
		{
			string[] lines = await File.ReadAllLinesAsync(Path.Combine(folder, "a.txt"), Token);
			Assert.Equal(["<<<<<<<< HEAD", "v1.12.2", "==========", "- of the card", "========", "v1.12.5"], lines.Take(6));
			await File.WriteAllLinesAsync(Path.Combine(folder, "a.txt"), [.. lines[1..5], .. lines.SkipWhile(line => !line.StartsWith(">>>", StringComparison.Ordinal)).Skip(1)], Token);
		}));
		Assert.Null(await TakeBackAsync(rig, folder => CardSandboxRig.WriteAsync(folder, "a.txt", Body("v1.12.5\n==========\n- of both\n"))));
	}

	// A project's image can ask git to show the base of a conflict too, and then other lines stand around what separates the sides.
	[Fact]
	public async Task OpenAsync_WhenTheImageAsksForAnotherStyleOfConflict_ShowsTheTwoSidesAlone()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		SettableSignIns environment = new(SandboxSignIn.None with { Environment = new Dictionary<string, string> { ["GIT_CONFIG_COUNT"] = "1", ["GIT_CONFIG_KEY_0"] = "merge.conflictStyle", ["GIT_CONFIG_VALUE_0"] = "diff3" } });
		await using CardSandboxRig rig = await ConflictAsync(source, Edit("the card's"), Edit("the target's"), environment);

		await using CardSandbox card = await rig.OpenAsync(1, 2, RoundKind.Resolve, s_merger);

		Assert.Equal(["<<<<<<< HEAD", "the card's", "=======", "the target's"], (await File.ReadAllLinesAsync(Path.Combine(CardSandboxRig.HostPath(card), "a.txt"), Token)).Take(4));
	}
}
