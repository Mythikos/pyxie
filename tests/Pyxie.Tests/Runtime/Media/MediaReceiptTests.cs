using System.Text.Json;

using Pyxie.Data.Entities;
using Pyxie.Data.Media;
using Pyxie.Runtime.Media;

using Xunit;

namespace Pyxie.Tests.Runtime.Media;

public sealed class MediaReceiptTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	/// <summary>Gets receipts with one thing wrong each, which recording the round would refuse or trip over.</summary>
	public static TheoryData<string> Refused =>
	[
		string.Empty,
		"[]",
		"{\"files\":[],\"problems\":null}",
		"{\"files\":[],\"problems\":[null]}",
		"{\"files\":[],\"problems\":[],\"examined\":-1}",
		"{\"files\":[],\"problems\":[]} more",
		$"{{\"files\":[{DamagedReceipts.File()},{DamagedReceipts.File(key: "\"files/b.txt\"")}],\"problems\":[]}}",
		$"{{\"files\":[{DamagedReceipts.File()},{DamagedReceipts.File(id: "\"7d4f5f0e-58a1-4f6e-9a55-0d7c1f0a2b12\"")}],\"problems\":[]}}",
		DamagedReceipts.WithFile(id: "\"00000000-0000-0000-0000-000000000000\""),
		DamagedReceipts.WithFile(cardId: "null"),
		DamagedReceipts.WithFile(roundId: "null"),
		DamagedReceipts.WithFile(uploadId: "\"7d4f5f0e-58a1-4f6e-9a55-0d7c1f0a2b12\""),
		DamagedReceipts.WithFile(key: "null"),
		DamagedReceipts.WithFile(key: "\" \""),
		DamagedReceipts.WithFile(name: "null"),
		DamagedReceipts.WithFile(name: "\" \""),
		DamagedReceipts.WithFile(length: "-1"),
		DamagedReceipts.WithFile(length: $"{MediaLimits.MaxFileBytes + 1}"),
		DamagedReceipts.WithFile(contentType: "null"),
		DamagedReceipts.WithFile(sha256: "null"),
		DamagedReceipts.WithFile(sha256: "\"\""),
	];

	[Theory]
	[MemberData(nameof(DamagedReceipts.Samples), MemberType = typeof(DamagedReceipts))]
	[MemberData(nameof(Refused))]
	public async Task Read_RefusesAReceiptPyxieDoesNotWriteForTheRound(string receipt)
	{
		await using MediaRig rig = new();
		await WriteTextAsync(rig, receipt);

		await Assert.ThrowsAnyAsync<JsonException>(() => MediaReceipt.ReadAsync(rig.Folder, 1, 1, Token));
	}

	[Fact]
	public async Task Read_TakesAReceiptOfTheRound()
	{
		await using MediaRig rig = new();
		await WriteTextAsync(rig, DamagedReceipts.WithFile(length: $"{MediaLimits.MaxFileBytes}"));

		MediaCollection receipt = await MediaReceipt.ReadAsync(rig.Folder, 1, 1, Token);

		MediaFile file = Assert.Single(receipt.Files);
		Assert.Equal(("a.txt", "files/a.txt", MediaLimits.MaxFileBytes), (file.Name, file.PublicationKey, file.Length));
		Assert.Equal((true, 1), (receipt.Complete, receipt.Examined));
	}

	[Fact]
	public async Task Read_OfARoundWithoutAReceipt_IsEmpty()
	{
		await using MediaRig rig = new();

		Assert.Same(MediaCollection.Empty, await MediaReceipt.ReadAsync(rig.Folder, 1, 1, Token));
	}

	[Fact]
	public async Task Write_IsReadBackAsItWas()
	{
		await using MediaRig rig = new();
		MediaFile file = new() { Id = Guid.NewGuid(), CardId = 1, RoundId = 1, PublicationKey = "files/a.txt", Name = "a.txt", Caption = "A", Commit = "abc", Length = 0, Sha256 = "AB" };

		await MediaReceipt.WriteAsync(rig.Folder, 1, new MediaCollection([file], ["one problem"], Complete: true) { Examined = 2 }, Token);
		MediaCollection receipt = await MediaReceipt.ReadAsync(rig.Folder, 1, 1, Token);

		Assert.Equivalent(file, Assert.Single(receipt.Files), strict: true);
		Assert.Equal(["one problem"], receipt.Problems);
		Assert.Equal((true, 2), (receipt.Complete, receipt.Examined));
	}

	private static async Task WriteTextAsync(MediaRig rig, string receipt)
	{
		string path = MediaPaths.Receipt(rig.Folder, 1);
		Directory.CreateDirectory(Path.GetDirectoryName(path) ?? rig.Folder);
		await File.WriteAllTextAsync(path, receipt, Token);
	}
}
