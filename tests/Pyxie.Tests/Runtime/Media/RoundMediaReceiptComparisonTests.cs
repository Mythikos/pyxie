using Pyxie.Data.Entities;
using Pyxie.Runtime.Media;

using Xunit;

namespace Pyxie.Tests.Runtime.Media;

/// <summary>A sealed receipt is what Pyxie wrote, so the only thing left to find out is whether it speaks of what this round published.</summary>
public sealed class RoundMediaReceiptComparisonTests
{
	private const string TwoFiles = "{\"version\":1,\"files\":[{\"path\":\"files/a.txt\",\"name\":\"a.txt\"},{\"path\":\"files/b.txt\",\"name\":\"b.txt\"}]}";

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Theory]
	[InlineData(3, "files/a.txt", false)]
	[InlineData(3, "files/a.txt", true)]
	[InlineData(1, "files/b.txt", false)]
	[InlineData(1, "files/b.txt", true)]
	[InlineData(2, "files/A.txt", false)]
	[InlineData(2, "files/other.txt", true)]
	public async Task AReceiptOfOtherPublications_IsReplacedAndTheFilesAreCollected(int examined, string key, bool complete)
	{
		await using MediaRig rig = new();
		string output = await PublishAsync(rig, TwoFiles);
		await MediaReceipt.WriteAsync(rig.Folder, 1, new MediaCollection([Stored(key)], ["one", "two"], complete) { Examined = examined }, Token);

		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, 1, 1, output, null, Token);

		Assert.Equal(["files/a.txt", "files/b.txt"], collected.Files.Select(file => file.PublicationKey));
		Assert.Equal([DamagedReceipts.Problem], collected.Problems);
		Assert.True(collected.Complete);
	}

	// What the time limit leaves: complete, with entries nobody looked at and a problem that says so.
	[Theory]
	[InlineData(TwoFiles)]
	[InlineData("{\"version\":1,\"files\":[{\"path\":\"files/a.txt\",\"name\":\"a.txt\"}]}")]
	[InlineData("not json")]
	[InlineData(null)]
	public async Task ACompleteReceiptThatFitsOrCannotBeCompared_IsLeftAlone(string? manifest)
	{
		await using MediaRig rig = new();
		string output = await PublishAsync(rig, manifest);
		MediaFile file = Stored("files/a.txt");
		await MediaReceipt.WriteAsync(rig.Folder, 1, new MediaCollection([file], ["out of time"], Complete: true) { Examined = 1 }, Token);
		byte[] before = await File.ReadAllBytesAsync(MediaPaths.Receipt(rig.Folder, 1), Token);

		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, 1, 1, output, null, Token);
		MediaCollection leftover = await rig.Rounds.ReadLeftoverReceiptAsync(rig.Project, 1, 1, output, Token);

		Assert.Equal(file.Id, Assert.Single(collected.Files).Id);
		Assert.Equal(file.Id, Assert.Single(leftover.Files).Id);
		Assert.Equal(["out of time"], collected.Problems);
		Assert.Equal(before, await File.ReadAllBytesAsync(MediaPaths.Receipt(rig.Folder, 1), Token));
	}

	private static MediaFile Stored(string key) => new() { Id = Guid.NewGuid(), CardId = 1, RoundId = 1, PublicationKey = key, Name = "a.txt", Length = 1, Sha256 = "AB" };

	private static async Task<string> PublishAsync(MediaRig rig, string? manifest)
	{
		string output = Path.Combine(rig.Folder, "out");
		Directory.CreateDirectory(Path.Combine(output, "media", "files"));
		await File.WriteAllTextAsync(Path.Combine(output, "media", "files", "a.txt"), "a", Token);
		await File.WriteAllTextAsync(Path.Combine(output, "media", "files", "b.txt"), "b", Token);
		if (manifest is not null)
		{
			await File.WriteAllTextAsync(Path.Combine(output, "media", "manifest.json"), manifest, Token);
		}

		return output;
	}
}
