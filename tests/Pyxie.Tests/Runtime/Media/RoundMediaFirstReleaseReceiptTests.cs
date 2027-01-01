using Microsoft.Extensions.Options;

using Pyxie.Runtime.Media;

using Xunit;

namespace Pyxie.Tests.Runtime.Media;

/// <summary>A round 1.0.0 left open has a receipt without a seal and without a count of the entries examined. The files it has are stored already, so it is used and not replaced.</summary>
public sealed class RoundMediaFirstReleaseReceiptTests
{
	private const string Uncollected = "This round's files could not all be collected. Any it published that are not attached to it are lost.";

	private static readonly Guid s_first = Guid.Parse("f0a784ca-8203-44de-b65d-d5acf7aa5de7");
	private static readonly Guid s_second = Guid.Parse("d4d9e9aa-b2d7-41af-8ffe-2689abc31551");

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task OpenReceipt_IsGoneOnWithFromTheStartOfTheManifest(bool noted)
	{
		await using MediaRig rig = new();
		string output = await ArrangeAsync(rig, FirstReleaseReceipts.Open);
		if (noted)
		{
			MediaCollection note = await rig.Rounds.NoteUncollectedAsync(rig.Project, 1, 1, Token);
			Assert.Equal((s_first, Uncollected), (Assert.Single(note.Files).Id, note.Problems[^1]));
		}

		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, 1, 1, output, "abc", Token);
		MediaCollection again = await rig.Rounds.CollectAsync(rig.Project, 1, 1, output, "abc", Token);

		Assert.Equal(["files/first.txt", "files/second.txt"], collected.Files.Select(file => file.PublicationKey));
		Assert.Equal(s_first, collected.Files[0].Id);
		Assert.Equal(FirstReleaseReceipts.GoneProblem, collected.Problems[0]);
		Assert.Equal(["'gone.txt'", "'again.txt'"], collected.Problems.Skip(1).Select(problem => problem.Split(' ')[0]));
		Assert.Equal((true, 4), (collected.Complete, collected.Examined));
		Assert.Equal(collected.Files.Select(file => file.Id), again.Files.Select(file => file.Id));
	}

	// The file that was gone is there now and is stored before the collection has passed the file the receipt came with.
	[Fact]
	public async Task OpenReceipt_WithAnEarlierFileThatCanBeStoredNow_StaysValidWhenThatCollectionIsCutOff()
	{
		await using MediaRig rig = new();
		string output = await ArrangeAsync(rig, FirstReleaseReceipts.Open);
		await File.WriteAllTextAsync(Path.Combine(output, "media", "files", "gone.txt"), "found", Token);
		using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
		using MediaStorage storage = new(rig.Open, rig.Pipeline.Database.ContextSource, new ActingTimeProvider(file => StopAt(file, 2, stop)), Options.Create(new MediaOptions()));
		RoundMedia stopped = new(rig.Pipeline.Database.ContextSource, storage, TimeProvider.System);

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped.CollectAsync(rig.Project, 1, 1, output, null, stop.Token));
		MediaCollection left = await MediaReceipt.ReadAsync(rig.Folder, 1, 1, Token);
		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, 1, 1, output, null, Token);

		Assert.Equal(["files/first.txt", "files/gone.txt"], left.Files.Select(file => file.PublicationKey));
		Assert.Equal(["files/first.txt", "files/gone.txt", "files/second.txt"], collected.Files.Select(file => file.PublicationKey));
		Assert.Equal(left.Files.Select(file => file.Id), collected.Files.Take(2).Select(file => file.Id));
		Assert.DoesNotContain(DamagedReceipts.Problem, collected.Problems);
	}

	[Theory]
	[InlineData(FirstReleaseReceipts.Open, 1)]
	[InlineData(FirstReleaseReceipts.Complete, 2)]
	public async Task Receipt_WhenTheManifestIsGoneOrCannotBeRead_KeepsItsFiles(string receipt, int files)
	{
		await using MediaRig rig = new();
		string output = await ArrangeAsync(rig, receipt);
		string manifest = Path.Combine(output, "media", "manifest.json");

		File.Delete(manifest);
		MediaCollection gone = await rig.Rounds.CollectAsync(rig.Project, 1, 1, output, null, Token);
		await File.WriteAllTextAsync(manifest, "not json", Token);
		MediaCollection unreadable = await rig.Rounds.CollectAsync(rig.Project, 1, 1, output, null, Token);
		MediaCollection recorded = await RoundMedia.ReadReceiptToRecordAsync(rig.Folder, 1, 1);

		Assert.Equal((files, files, files), (gone.Files.Count, unreadable.Files.Count, recorded.Files.Count));
		Assert.DoesNotContain(DamagedReceipts.Problem, recorded.Problems);
	}

	[Fact]
	public async Task CompleteReceipt_ThatAnswersForEveryEntry_IsTheRoundsCollection()
	{
		await using MediaRig rig = new();
		string output = await ArrangeAsync(rig, FirstReleaseReceipts.Complete);

		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, 1, 1, output, null, Token);

		Assert.Equal([s_first, s_second], collected.Files.Select(file => file.Id));
		Assert.Equal([FirstReleaseReceipts.GoneProblem, FirstReleaseReceipts.DuplicateProblem], collected.Problems);
	}

	[Theory]
	[InlineData("{\"files\":[],\"problems\":[],\"complete\":true}")]
	[InlineData("{\"files\":[],\"problems\":[\"a\",\"b\",\"c\"],\"complete\":true}")]
	[InlineData("{\"files\":[],\"problems\":[\"a\",\"b\",\"c\"],\"complete\":true,\"examined\":3}")]
	public async Task CompleteReceipt_ThatLeavesOutAnEntry_IsCollectedAgain(string receipt)
	{
		await using MediaRig rig = new();
		string output = await ArrangeAsync(rig, receipt);

		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, 1, 1, output, null, Token);

		Assert.Equal(["files/first.txt", "files/second.txt"], collected.Files.Select(file => file.PublicationKey));
		Assert.Equal(DamagedReceipts.Problem, collected.Problems[0]);
	}

	// One character of the receipt is another, so the file it records is not one that is stored.
	[Theory]
	[InlineData("f0a784ca", "f0a784cb", FirstReleaseReceipts.Complete)]
	[InlineData("f0a784ca", "f0a784cb", FirstReleaseReceipts.Open)]
	[InlineData("A7937B64", "A7937B65", FirstReleaseReceipts.Complete)]
	[InlineData("\"length\": 5", "\"length\": 4", FirstReleaseReceipts.Complete)]
	public async Task Receipt_OfAFileThatIsNotStored_IsCollectedAgain(string from, string to, string receipt)
	{
		await using MediaRig rig = new();
		string output = await ArrangeAsync(rig, receipt.Replace(from, to, StringComparison.Ordinal));

		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, 1, 1, output, null, Token);

		Assert.Equal(["files/first.txt", "files/second.txt"], collected.Files.Select(file => file.PublicationKey));
		Assert.Equal("first", await File.ReadAllTextAsync(MediaPaths.Object(rig.Folder, collected.Files[0].Id), Token));
		Assert.Equal(DamagedReceipts.Problem, collected.Problems[0]);
	}

	// 1.0.0 would have had a problem for the entry before the file.
	[Fact]
	public async Task OpenReceipt_ThatLeavesOutAnEntryBeforeItsLastFile_IsCollectedAgain()
	{
		await using MediaRig rig = new();
		string output = await ArrangeAsync(rig, $"{{\"files\":[{DamagedReceipts.File(id: $"\"{s_first}\"", key: "\"files/first.txt\"", length: "5", sha256: "\"A7937B64B8CAA58F03721BB6BACF5C78CB235FEBE0E70B1B84CD99541461A08E\"")}],\"problems\":[],\"complete\":false}}");

		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, 1, 1, output, null, Token);

		Assert.Equal(["files/first.txt", "files/second.txt"], collected.Files.Select(file => file.PublicationKey));
		Assert.Equal(DamagedReceipts.Problem, collected.Problems[0]);
	}

	private static void StopAt(int file, int last, CancellationTokenSource stop)
	{
		if (file == last)
		{
			stop.Cancel();
		}
	}

	private static async Task<string> ArrangeAsync(MediaRig rig, string receipt)
	{
		string output = Path.Combine(rig.Folder, "out");
		Directory.CreateDirectory(Path.Combine(output, "media", "files"));
		await File.WriteAllTextAsync(Path.Combine(output, "media", "files", "first.txt"), "first", Token);
		await File.WriteAllTextAsync(Path.Combine(output, "media", "files", "second.txt"), "second", Token);
		await File.WriteAllTextAsync(Path.Combine(output, "media", "manifest.json"), FirstReleaseReceipts.Manifest, Token);
		Directory.CreateDirectory(Path.Combine(MediaPaths.Root(rig.Folder), "objects"));
		await File.WriteAllTextAsync(MediaPaths.Object(rig.Folder, s_first), "first", Token);
		await File.WriteAllTextAsync(MediaPaths.Object(rig.Folder, s_second), "second", Token);
		string path = MediaPaths.Receipt(rig.Folder, 1);
		Directory.CreateDirectory(Path.GetDirectoryName(path) ?? rig.Folder);
		await File.WriteAllTextAsync(path, receipt, Token);

		return output;
	}
}
