using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using Pyxie.Data.Entities;
using Pyxie.Data.Media;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Runtime.Media;
using Pyxie.Tests.Runtime.Orchestration;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Media;

/// <summary>While a round is open and its receipt cannot be read, nobody knows which stored files are its own, so cleanup removes none and does the rest of its work.</summary>
public sealed class MediaMaintenanceReceiptTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Theory]
	[MemberData(nameof(DamagedReceipts.Samples), MemberType = typeof(DamagedReceipts))]
	public async Task Sweep_WithADamagedReceiptOfAnOpenRound_KeepsStoredFilesAndCleansUpTheRest(string receipt)
	{
		await using MediaRig rig = new();
		(PipelineWork work, MediaFile file, string abandoned) = await ArrangeAsync(rig);
		await File.WriteAllTextAsync(MediaPaths.Receipt(rig.Folder, work.RoundId), receipt, Token);
		using CapturingLoggerProvider logs = new();
		using LoggerFactory loggers = new([logs]);
		using MediaMaintenance maintenance = new(rig.Open, rig.Pipeline.Database.ContextSource, rig.Storage, rig.Pipeline.Database.Clock, loggers.CreateLogger<MediaMaintenance>());

		await maintenance.SweepAsync(rig.Project, Token);

		await AssertOnlyStoredFilesAreKeptAsync(rig, file, abandoned);
		Assert.Equal(1, logs.Count(LogLevel.Warning, $"round {work.RoundId}"));

		ResultAssert.Succeeded(await rig.Pipeline.Pipeline.InterruptAsync(work.RoundId, new RoundReport("Stopped", null), Token));
		await maintenance.SweepAsync(rig.Project, Token);

		Assert.False(File.Exists(MediaPaths.Receipt(rig.Folder, work.RoundId)));
		Assert.False(File.Exists(MediaPaths.Object(rig.Folder, file.Id)), "Nothing needs the file once its round ended without it.");
	}

	[Fact]
	public async Task Sweep_WithAReceiptAnotherProgramHolds_KeepsStoredFilesAndCleansUpTheRest()
	{
		await using MediaRig rig = new();
		(PipelineWork work, MediaFile file, string abandoned) = await ArrangeAsync(rig);

		await using (new FileStream(MediaPaths.Receipt(rig.Folder, work.RoundId), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			await rig.Maintenance.SweepAsync(rig.Project, Token);
		}

		await AssertOnlyStoredFilesAreKeptAsync(rig, file, abandoned);
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task Maintenance_WithADamagedReceipt_KeepsRunning()
	{
		await using MediaRig rig = new();
		(PipelineWork work, _, string abandoned) = await ArrangeAsync(rig);
		await File.WriteAllTextAsync(MediaPaths.Receipt(rig.Folder, work.RoundId), "{}", Token);

		await rig.Maintenance.StartAsync(Token);
		while (File.Exists(abandoned) && rig.Maintenance.ExecuteTask is { IsCompleted: false })
		{
			await Task.Delay(TimeSpan.FromMilliseconds(20), Token);
		}

		// The sweep commits and returns while the storage is held, so holding it means the sweep has ended.
		using (await rig.Storage.AcquireAsync(Token))
		{
			Assert.False(File.Exists(abandoned));
		}

		Assert.True(rig.Maintenance.ExecuteTask is { IsCompleted: false }, $"Maintenance ended, which stops Pyxie: {rig.Maintenance.ExecuteTask?.Exception}");
		await rig.Maintenance.StopAsync(Token);
	}

	// An open round with a stored file, an upload session that has expired, and a file an upload left half received.
	private static async Task<(PipelineWork Work, MediaFile File, string Abandoned)> ArrangeAsync(MediaRig rig)
	{
		await rig.BeginAsync();
		rig.Pipeline.Database.Clock.Advance(MediaLimits.UploadLifetime);
		await TestData.AddCardAsync(rig.Pipeline.Database, "Card");
		PipelineWork work = await rig.Pipeline.ClaimAsync();
		Assert.Equal((1, 1), (work.CardId, work.RoundId));
		string output = Path.Combine(rig.Folder, "out");
		Directory.CreateDirectory(Path.Combine(output, "media", "files"));
		await File.WriteAllTextAsync(Path.Combine(output, "media", "files", "result.txt"), "result", Token);
		await File.WriteAllTextAsync(Path.Combine(output, "media", "manifest.json"), "{\"version\":1,\"files\":[{\"path\":\"files/result.txt\",\"name\":\"result.txt\"}]}", Token);
		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, work.CardId, work.RoundId, output, null, Token);
		string abandoned = Path.Combine(MediaPaths.Root(rig.Folder), "staging", $"{Guid.NewGuid():N}.part");
		await File.WriteAllTextAsync(abandoned, "half", Token);

		return (work, Assert.Single(collected.Files), abandoned);
	}

	private static async Task AssertOnlyStoredFilesAreKeptAsync(MediaRig rig, MediaFile file, string abandoned)
	{
		Assert.True(File.Exists(MediaPaths.Object(rig.Folder, file.Id)), "The open round may still need the file.");
		Assert.False(File.Exists(abandoned));
		await using ProjectDbContext context = rig.Pipeline.Database.CreateContext();
		Assert.Empty(await context.MediaUploads.ToListAsync(Token));
	}
}
