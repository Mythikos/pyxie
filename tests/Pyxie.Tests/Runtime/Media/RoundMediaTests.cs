using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using Pyxie.Data.Entities;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Runtime.Media;
using Pyxie.Tests.Runtime.Processes;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Media;

public sealed class RoundMediaTests
{
	private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);
	private const string Uncollected = "This round's files could not all be collected. Any it published that are not attached to it are lost.";

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact]
	public async Task Collection_IsDurableAndIdempotentAndIgnoresUnpublishedFiles()
	{
		await using MediaRig rig = new();
		string output = await PublishAsync(rig, [new() { Path = "files/result.txt", Name = "result.txt", Caption = "Useful" }]);
		await File.WriteAllTextAsync(Path.Combine(output, "media", "files", "unpublished.txt"), "private", Token);
		MediaCollection first = await rig.Rounds.CollectAsync(rig.Project, 1, 2, output, "abc", Token);
		MediaFile file = Assert.Single(first.Files);
		Assert.Empty(first.Problems);
		Assert.Equal("abc", file.Commit);
		Assert.Equal(Encoding.UTF8.GetBytes("result"), await File.ReadAllBytesAsync(MediaPaths.Object(rig.Folder, file.Id), Token));
		Assert.Equal(Convert.ToHexString(SHA256.HashData("result"u8)), file.Sha256);
		MediaCollection second = await rig.Rounds.CollectAsync(rig.Project, 1, 2, output, null, Token);
		Assert.Equal(file.Id, Assert.Single(second.Files).Id);
		Assert.Single(Directory.EnumerateFiles(Path.Combine(MediaPaths.Root(rig.Folder), "objects")));
	}

	[Theory]
	[InlineData("../secret")]
	[InlineData("/etc/passwd")]
	[InlineData("files/../../secret")]
	[InlineData("files\\result.txt")]
	[InlineData("files/result.txt:stream")]
	[InlineData("files/./result.txt")]
	[InlineData("files/result.txt.")]
	public async Task Collection_RejectsEscapesAndAmbiguousPaths(string path)
	{
		await using MediaRig rig = new();
		string output = await PublishAsync(rig, [new() { Path = path, Name = "result.txt" }]);
		MediaCollection result = await rig.Rounds.CollectAsync(rig.Project, 1, 2, output, null, Token);
		Assert.Empty(result.Files);
		Assert.NotEmpty(result.Problems);
	}

	[Fact]
	public async Task Collection_RejectsDuplicatePathsAndDirectorySourcesButKeepsGoodFiles()
	{
		await using MediaRig rig = new();
		string output = await PublishAsync(rig, [new() { Path = "files/result.txt", Name = "result.txt" }, new() { Path = "files/result.txt", Name = "duplicate.txt" }, new() { Path = "files/folder", Name = "folder" }]);
		Directory.CreateDirectory(Path.Combine(output, "media", "files", "folder"));
		MediaCollection result = await rig.Rounds.CollectAsync(rig.Project, 1, 2, output, null, Token);
		Assert.Single(result.Files);
		Assert.Equal(2, result.Problems.Count);
	}

	[Fact]
	public async Task Collection_ResumesAPartialReceiptWithoutDuplicatingItsObjects()
	{
		await using MediaRig rig = new();
		string output = await PublishAsync(rig, [new() { Path = "files/result.txt", Name = "first.txt" }]);
		MediaCollection first = await rig.Rounds.CollectAsync(rig.Project, 1, 2, output, null, Token);
		await File.WriteAllTextAsync(MediaPaths.Receipt(rig.Folder, 2), JsonSerializer.Serialize(first with { Complete = false }, s_json), Token);
		await PublishAsync(rig, [new() { Path = "files/result.txt", Name = "first.txt" }, new() { Path = "files/second.txt", Name = "second.txt" }]);
		await File.WriteAllTextAsync(Path.Combine(output, "media", "files", "second.txt"), "second", Token);
		MediaCollection resumed = await rig.Rounds.CollectAsync(rig.Project, 1, 2, output, null, Token);
		Assert.Equal(2, resumed.Files.Count);
		Assert.Equal(first.Files[0].Id, resumed.Files[0].Id);
		Assert.True(resumed.Complete);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task NoteUncollected_KeepsWhatTheReceiptHasAndReturnsTheNoteEvenWhenItCannotBeWritten(bool unwritable)
	{
		await using MediaRig rig = new();
		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, 1, 2, await PublishAsync(rig, [new() { Path = "files/result.txt", Name = "result.txt" }, new() { Path = "files/gone.txt", Name = "gone.txt" }]), null, Token);
		MediaFile file = Assert.Single(collected.Files);
		await MediaReceipt.WriteAsync(rig.Folder, 2, collected with { Complete = false }, Token);
		if (unwritable)
		{
			Directory.CreateDirectory(MediaPaths.Receipt(rig.Folder, 2) + ".part");
		}

		MediaCollection noted = await rig.Rounds.NoteUncollectedAsync(rig.Project, 1, 2, Token);

		Assert.Equal(file.Id, Assert.Single(noted.Files).Id);
		Assert.Equal((2, Uncollected), (noted.Problems.Count, noted.Problems[^1]));
		Assert.Equal(unwritable ? 1 : 2, (await MediaReceipt.ReadAsync(rig.Folder, 1, 2, Token)).Problems.Count);
	}

	[Fact]
	public async Task NoteUncollected_WhenTheCollectionHadEnded_AddsNothingBecauseNothingIsLost()
	{
		await using MediaRig rig = new();
		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, 1, 2, await PublishAsync(rig, [new() { Path = "files/result.txt", Name = "result.txt" }]), null, Token);
		byte[] before = await File.ReadAllBytesAsync(MediaPaths.Receipt(rig.Folder, 2), Token);

		MediaCollection noted = await rig.Rounds.NoteUncollectedAsync(rig.Project, 1, 2, Token);

		Assert.Equal(Assert.Single(collected.Files).Id, Assert.Single(noted.Files).Id);
		Assert.Empty(noted.Problems);
		Assert.Equal(before, await File.ReadAllBytesAsync(MediaPaths.Receipt(rig.Folder, 2), Token));
	}

	[Fact]
	public async Task NoteUncollected_WhenTheReceiptCannotBeRead_ReturnsTheNoteAndLeavesTheReceipt()
	{
		await using MediaRig rig = new();
		await rig.Rounds.CollectAsync(rig.Project, 1, 2, await PublishAsync(rig, [new() { Path = "files/result.txt", Name = "result.txt" }]), null, Token);
		string receipt = MediaPaths.Receipt(rig.Folder, 2);
		string before = await File.ReadAllTextAsync(receipt, Token);

		await using (new FileStream(receipt, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			MediaCollection noted = await rig.Rounds.NoteUncollectedAsync(rig.Project, 1, 2, Token);

			Assert.Empty(noted.Files);
			Assert.Equal([Uncollected], noted.Problems);
		}

		Assert.Equal(before, await File.ReadAllTextAsync(receipt, Token));
	}

	[Fact]
	public async Task Collection_ThatWaitsForOtherRoundsToStoreTheirFiles_StillHasAllOfItsTime()
	{
		ManualTimeProvider clock = new();
		await using MediaRig rig = new(clock: clock);
		string output = await PublishAsync(rig, [new() { Path = "files/result.txt", Name = "result.txt" }]);
		Task<MediaCollection> collecting;
		using (await rig.Storage.AcquireAsync(Token))
		{
			collecting = rig.Rounds.CollectAsync(rig.Project, 1, 2, output, null, Token);
			clock.Advance(TimeSpan.FromDays(1));
			Assert.False(collecting.IsCompleted, "The storage is still held.");
		}

		MediaCollection collected = await collecting;

		Assert.Single(collected.Files);
		Assert.Empty(collected.Problems);
	}

	[Fact]
	public async Task Collection_ThatRunsOutOfTime_KeepsWhatWasStoredAndSaysTheRestIsLost()
	{
		await using MediaRig rig = new(clock: new ExpiredTimeProvider());
		string output = await PublishAsync(rig, [new() { Path = "files/result.txt", Name = "result.txt" }]);
		await using MediaRig stored = new();
		MediaCollection first = await stored.Rounds.CollectAsync(stored.Project, 1, 2, await PublishAsync(stored, [new() { Path = "files/result.txt", Name = "first.txt" }]), null, Token);
		await MediaReceipt.WriteAsync(rig.Folder, 2, first with { Complete = false }, Token);

		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, 1, 2, output, null, Token);

		Assert.Equal(first.Files[0].Id, Assert.Single(collected.Files).Id);
		Assert.Equal([Uncollected], collected.Problems);
	}

	// A receipt as Pyxie leaves it when it stops after the second entry. The first and the third, a duplicate, failed.
	[Fact]
	public async Task Collection_ResumedAfterAnEntryFailed_ReportsThatEntryOnceAndNotWhatStoppedIt()
	{
		await using MediaRig rig = new();
		MediaManifestEntry[] entries = [new() { Path = "files/gone.txt", Name = "gone.txt" }, new() { Path = "files/result.txt", Name = "result.txt" }, new() { Path = "files/result.txt", Name = "again.txt" }];
		string output = await PublishAsync(rig, entries);
		MediaCollection first = await rig.Rounds.CollectAsync(rig.Project, 1, 2, output, null, Token);
		Assert.Equal(["'gone.txt'", "'again.txt'"], first.Problems.Select(problem => problem.Split(' ')[0]));
		await File.WriteAllTextAsync(MediaPaths.Receipt(rig.Folder, 2), JsonSerializer.Serialize(first with { Complete = false }, s_json), Token);
		await rig.Rounds.NoteUncollectedAsync(rig.Project, 1, 2, Token);
		await PublishAsync(rig, [.. entries, new() { Path = "files/result.txt", Name = "last.txt" }]);

		MediaCollection resumed = await rig.Rounds.CollectAsync(rig.Project, 1, 2, output, null, Token);

		Assert.Equal(first.Files[0].Id, Assert.Single(resumed.Files).Id);
		Assert.Equal(["'gone.txt'", "'again.txt'", "'last.txt'"], resumed.Problems.Select(problem => problem.Split(' ')[0]));
		Assert.True(resumed.Complete);
	}

	[Fact]
	public async Task Maintenance_KeepsReceiptObjectsUntilRoundMetadataCommits()
	{
		await using MediaRig rig = new();
		await TestData.AddCardAsync(rig.Pipeline.Database, "Card");
		PipelineWork work = await rig.Pipeline.ClaimAsync();
		string output = await PublishAsync(rig, [new() { Path = "files/result.txt", Name = "result.txt" }]);
		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, work.CardId, work.RoundId, output, null, Token);
		await rig.Maintenance.SweepAsync(rig.Project, Token);
		Assert.True(File.Exists(MediaPaths.Object(rig.Folder, collected.Files[0].Id)));
		ResultAssert.Succeeded(await rig.Pipeline.Pipeline.InterruptAsync(work.RoundId, new RoundReport("Stopped", null) { Media = collected.Files }, Token));
		await rig.Maintenance.SweepAsync(rig.Project, Token);
		Assert.False(File.Exists(MediaPaths.Receipt(rig.Folder, work.RoundId)));
		Assert.True(File.Exists(MediaPaths.Object(rig.Folder, collected.Files[0].Id)));
		await using ProjectDbContext context = rig.Pipeline.Database.CreateContext();
		Assert.Single(await context.MediaFiles.ToListAsync(Token));
	}

	[Theory]
	[InlineData("{\"version\":2,\"files\":[]}")]
	[InlineData("{\"version\":1,\"files\":null}")]
	[InlineData("not json")]
	public async Task Collection_MalformedManifestReturnsAProblemWithoutThrowing(string manifest)
	{
		await using MediaRig rig = new();
		string output = await PublishAsync(rig, []);
		await File.WriteAllTextAsync(Path.Combine(output, "media", "manifest.json"), manifest, Token);
		MediaCollection result = await rig.Rounds.CollectAsync(rig.Project, 1, 2, output, null, Token);
		Assert.Empty(result.Files);
		Assert.NotEmpty(result.Problems);
	}

	private static async Task<string> PublishAsync(MediaRig rig, IReadOnlyList<MediaManifestEntry> entries)
	{
		string output = Path.Combine(rig.Folder, "out");
		Directory.CreateDirectory(Path.Combine(output, "media", "files"));
		await File.WriteAllTextAsync(Path.Combine(output, "media", "files", "result.txt"), "result", Token);
		await File.WriteAllTextAsync(Path.Combine(output, "media", "manifest.json"), JsonSerializer.Serialize(new MediaManifest { Files = entries }, s_json), Token);
		return output;
	}
}
