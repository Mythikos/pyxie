using System.Security.Cryptography;
using System.Text;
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
		"{\"files\":[],\"problems\":[\"\\ud800\"]}",
		"{\"files\":[],\"problems\":[],\"examined\":1}",
		$"{{\"files\":[],\"problems\":[{string.Join(',', Enumerable.Repeat("\"a\"", 51))}],\"examined\":51}}",
		$"{{\"files\":[{string.Join(',', Enumerable.Range(0, 51).Select(index => DamagedReceipts.File(id: $"\"{index + 1:x8}-0000-0000-0000-000000000000\"", key: $"\"files/{index}\"")))}],\"problems\":[]}}",
		"{\"seal\":1,\"receipt\":{\"files\":[],\"problems\":[]}}",
		"{\"seal\":\"\\ud800\",\"receipt\":{\"files\":[],\"problems\":[]}}",
		"{\"seal\":\"AB\"}",
		DamagedReceipts.WithFile(examined: 0),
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
		DamagedReceipts.WithFile(id: "\"7d4f5f0e-58a1-4f6e-9a55-0d7c1f0a2b12\""),
		DamagedReceipts.WithFile(length: "2"),
		DamagedReceipts.WithFile(sha256: "\"AB\""),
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
		await WriteTextAsync(rig, DamagedReceipts.WithFile());

		MediaCollection receipt = await MediaReceipt.ReadAsync(rig.Folder, 1, 1, Token);

		MediaFile file = Assert.Single(receipt.Files);
		Assert.Equal(("a.txt", "files/a.txt", 1), (file.Name, file.PublicationKey, file.Length));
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
		MediaFile file = new() { Id = Guid.NewGuid(), CardId = 1, RoundId = 1, PublicationKey = "files/a.txt", Name = "a.txt", Caption = "A", Commit = "abc", Length = MediaLimits.MaxFileBytes, Sha256 = "AB" };

		await MediaReceipt.WriteAsync(rig.Folder, 1, new MediaCollection([file], ["one problem"], Complete: true) { Examined = 2 }, Token);
		MediaCollection receipt = await MediaReceipt.ReadAsync(rig.Folder, 1, 1, Token);

		Assert.Equivalent(file, Assert.Single(receipt.Files), strict: true);
		Assert.Equal(["one problem"], receipt.Problems);
		Assert.Equal((true, 2), (receipt.Complete, receipt.Examined));
	}

	// A build that adds a field to a receipt must not turn the receipts already written into damaged ones.
	[Fact]
	public async Task Read_TakesASealedReceiptWithAFieldItDoesNotKnow()
	{
		await using MediaRig rig = new();
		const string Content = "{ \"files\":[], \"problems\":[\"a\"], \"complete\":true, \"examined\":1, \"later\":[1] }";
		await WriteTextAsync(rig, $"{{\"seal\":\"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Content)))}\",\"receipt\":{Content}}}");

		MediaCollection receipt = await MediaReceipt.ReadAsync(rig.Folder, 1, 1, Token);

		Assert.Equal(["a"], receipt.Problems);
		Assert.Equal((true, 1), (receipt.Complete, receipt.Examined));
	}

	[Fact]
	public async Task Read_OfAReceiptWithOneByteChangedOrCutOff_NeverGivesAnythingElse()
	{
		await using MediaRig rig = new();
		MediaFile file = new() { Id = Guid.NewGuid(), CardId = 1, RoundId = 1, PublicationKey = "files/a.txt", Name = "a.txt", Length = 3, Sha256 = "AB" };
		MediaCollection written = new([file], ["one problem"], Complete: true) { Examined = 2 };
		await MediaReceipt.WriteAsync(rig.Folder, 1, written, Token);
		string path = MediaPaths.Receipt(rig.Folder, 1);
		byte[] good = await File.ReadAllBytesAsync(path, Token);

		for (int index = 0; index < good.Length; index++)
		{
			await File.WriteAllBytesAsync(path, good[..index], Token);
			await Assert.ThrowsAnyAsync<JsonException>(() => MediaReceipt.ReadAsync(rig.Folder, 1, 1, Token));

			byte[] changed = [.. good];
			changed[index] ^= 1;
			await File.WriteAllBytesAsync(path, changed, Token);
			await Assert.ThrowsAnyAsync<JsonException>(() => MediaReceipt.ReadAsync(rig.Folder, 1, 1, Token));
		}
	}

	// A receipt without a seal counts only with its files, so the file most of these have is stored and the receipt is refused for what is wrong with it.
	private static async Task WriteTextAsync(MediaRig rig, string receipt)
	{
		string path = MediaPaths.Receipt(rig.Folder, 1);
		Directory.CreateDirectory(Path.GetDirectoryName(path) ?? rig.Folder);
		await File.WriteAllTextAsync(path, receipt, Token);
		string stored = MediaPaths.Object(rig.Folder, Guid.Parse(DamagedReceipts.FileId));
		Directory.CreateDirectory(Path.GetDirectoryName(stored) ?? rig.Folder);
		await File.WriteAllTextAsync(stored, DamagedReceipts.FileContent, Token);
	}
}
