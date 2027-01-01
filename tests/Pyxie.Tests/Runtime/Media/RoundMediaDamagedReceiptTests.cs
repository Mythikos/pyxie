using Pyxie.Data.Entities;
using Pyxie.Runtime.Media;

using Xunit;

namespace Pyxie.Tests.Runtime.Media;

/// <summary>A receipt that can be opened but not understood never becomes readable, so the round's files are collected again from where the agent left them.</summary>
public sealed class RoundMediaDamagedReceiptTests
{
	private const string Uncollected = "This round's files could not all be collected. Any it published that are not attached to it are lost.";

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Theory]
	[MemberData(nameof(DamagedReceipts.Samples), MemberType = typeof(DamagedReceipts))]
	public async Task Collection_OverADamagedReceipt_StartsOverAndSaysFilesMayBeMissing(string receipt)
	{
		await using MediaRig rig = new();
		string output = await PublishAsync(rig);
		await WriteReceiptAsync(rig, receipt);

		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, 1, 1, output, "abc", Token);
		MediaCollection again = await rig.Rounds.CollectAsync(rig.Project, 1, 1, output, null, Token);

		MediaFile file = Assert.Single(collected.Files);
		Assert.Equal(("result.txt", 1, 1), (file.Name, file.CardId, file.RoundId));
		Assert.Equal([DamagedReceipts.Problem], collected.Problems);
		Assert.True(collected.Complete);
		Assert.Equal(file.Id, Assert.Single(again.Files).Id);
		Assert.Equal([DamagedReceipts.Problem], again.Problems);
	}

	[Fact]
	public async Task Collection_OverADamagedReceiptWithNothingPublished_StillSaysFilesMayBeMissing()
	{
		await using MediaRig rig = new();
		await WriteReceiptAsync(rig, "{}");

		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, 1, 1, Path.Combine(rig.Folder, "out"), null, Token);

		Assert.Empty(collected.Files);
		Assert.Equal([DamagedReceipts.Problem], collected.Problems);
	}

	[Theory]
	[MemberData(nameof(DamagedReceipts.Samples), MemberType = typeof(DamagedReceipts))]
	public async Task NoteUncollected_OverADamagedReceipt_ReplacesItSoALaterCollectionGoesOn(string receipt)
	{
		await using MediaRig rig = new();
		string output = await PublishAsync(rig);
		await WriteReceiptAsync(rig, receipt);

		await rig.Rounds.NoteUncollectedAsync(rig.Project, 1, 1, Token);
		MediaCollection noted = await rig.Rounds.NoteUncollectedAsync(rig.Project, 1, 1, Token);
		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, 1, 1, output, null, Token);

		Assert.Equal([DamagedReceipts.Problem, Uncollected], noted.Problems);
		Assert.Single(collected.Files);
		Assert.Equal([DamagedReceipts.Problem], collected.Problems);
	}

	[Theory]
	[MemberData(nameof(DamagedReceipts.Samples), MemberType = typeof(DamagedReceipts))]
	public async Task Recording_WithADamagedReceipt_SaysFilesMayBeMissing(string receipt)
	{
		await using MediaRig rig = new();
		await WriteReceiptAsync(rig, receipt);

		MediaCollection recorded = await RoundMedia.ReadReceiptToRecordAsync(rig.Folder, 1, 1);

		Assert.Empty(recorded.Files);
		Assert.Equal([DamagedReceipts.Problem], recorded.Problems);
	}

	private static async Task<string> PublishAsync(MediaRig rig)
	{
		string output = Path.Combine(rig.Folder, "out");
		Directory.CreateDirectory(Path.Combine(output, "media", "files"));
		await File.WriteAllTextAsync(Path.Combine(output, "media", "files", "result.txt"), "result", Token);
		await File.WriteAllTextAsync(Path.Combine(output, "media", "manifest.json"), "{\"version\":1,\"files\":[{\"path\":\"files/result.txt\",\"name\":\"result.txt\"}]}", Token);

		return output;
	}

	private static async Task WriteReceiptAsync(MediaRig rig, string receipt)
	{
		string path = MediaPaths.Receipt(rig.Folder, 1);
		Directory.CreateDirectory(Path.GetDirectoryName(path) ?? rig.Folder);
		await File.WriteAllTextAsync(path, receipt, Token);
	}
}
