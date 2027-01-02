using System.Globalization;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Runtime.Media;
using Pyxie.Runtime.Sandboxes;
using Pyxie.Tests.Runtime.Media;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Orchestration;

/// <summary>Two cards were left running, and something is wrong with the files of the first. That never keeps the second, or the pipeline, from going on.</summary>
public sealed class PipelineMediaReceiptRecoveryTests
{
	private const string Uncollected = "This round's files could not all be collected. Any it published that are not attached to it are lost.";

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Theory(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	[MemberData(nameof(DamagedReceipts.Samples), MemberType = typeof(DamagedReceipts))]
	public async Task Restart_WithADamagedReceipt_CollectsThatRoundAgainAndBothCardsGoOn(string receipt)
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		await WriteReceiptAsync(harness, affected, receipt);

		await RestartAsync(harness);

		await AssertInterruptedAsync(harness, affected, "before the crash 1", DamagedReceipts.Problem);
		await AssertInterruptedAsync(harness, other, "before the crash 2", report: null);
		await harness.StartPipelineAsync();
		await harness.WaitForLaneAsync(other.CardId, CardLane.Complete, RuntimeTestTimeouts.Wait);
		await harness.WaitForLaneAsync(affected.CardId, CardLane.Complete, RuntimeTestTimeouts.Wait);
	}

	// Nothing about these receipts alone is wrong. Only the manifest shows that they leave the file out.
	[Theory(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	[InlineData("{\"files\":[],\"problems\":[],\"complete\":true}")]
	[InlineData("{\"files\":[],\"problems\":[],\"complete\":true,\"examined\":0}")]
	public async Task Restart_WithACompleteReceiptThatLeavesOutThePublishedFile_CollectsThatRoundAgain(string receipt)
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		await WriteReceiptAsync(harness, affected, receipt);

		await RestartAsync(harness);

		await AssertInterruptedAsync(harness, affected, "before the crash 1", DamagedReceipts.Problem);
		await AssertInterruptedAsync(harness, other, "before the crash 2", report: null);
	}

	// The marker only says whether the folder is still the round's, and a receipt that has everything needs nothing from there.
	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task Restart_WithACompleteReceiptAndAMarkerAnotherProgramHolds_TakesTheReceiptAsItIs()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		await CollectAsync(harness, affected);

		await using (new FileStream(Marker(harness, affected), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			await RestartAsync(harness);
		}

		await AssertInterruptedAsync(harness, affected, "before the crash 1", report: null);
		await AssertInterruptedAsync(harness, other, "before the crash 2", report: null);
	}

	// The marker names another round, so what is in the folder says nothing about this receipt.
	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task Restart_WithACompleteReceiptAndTheOutputOfAnotherRound_TakesTheReceiptAsItIs()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		await WriteReceiptAsync(harness, affected, "{\"files\":[],\"problems\":[\"One file was too large.\"],\"complete\":true,\"examined\":1}");
		await File.WriteAllTextAsync(Marker(harness, affected), "999", Token);

		await RestartAsync(harness);

		await AssertInterruptedAsync(harness, affected, content: null, "One file was too large.");
		await AssertInterruptedAsync(harness, other, "before the crash 2", report: null);
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task Restart_WithADamagedReceiptAndTheOutputOfAnotherRound_SaysFilesMayBeMissing()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		await WriteReceiptAsync(harness, affected, "{}");
		await File.WriteAllTextAsync(Marker(harness, affected), "999", Token);

		await RestartAsync(harness);

		await AssertInterruptedAsync(harness, affected, content: null, DamagedReceipts.Problem);
		await AssertInterruptedAsync(harness, other, "before the crash 2", report: null);
	}

	[Theory(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Restart_WithAReceiptOrMarkerAnotherProgramHolds_InterruptsThatRoundWithoutItsFiles(bool receipt)
	{
		using CapturingLoggerProvider logs = new();
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1, configure: services => services.AddLogging(builder => builder.AddProvider(logs)));
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		if (receipt)
		{
			await WriteReceiptAsync(harness, affected, DamagedReceipts.WithFile());
		}

		await using (new FileStream(receipt ? MediaPaths.Receipt(harness.ProjectFolder, affected.RoundId) : Marker(harness, affected), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			await RestartAsync(harness);
		}

		await AssertInterruptedAsync(harness, affected, content: null, Uncollected);
		await AssertInterruptedAsync(harness, other, "before the crash 2", report: null);
		Assert.Equal(1, logs.Count(LogLevel.Warning, $"round {affected.RoundId} of card {affected.CardId}"));
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task Restart_WhenOneCardsContainersCannotBeRemoved_InterruptsThatRoundWithoutItsFiles()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		harness.Sandboxes.QuiesceFailure = cardId => cardId == affected.CardId ? new SandboxException("docker rm failed.") : null;

		await RestartAsync(harness);

		await AssertInterruptedAsync(harness, affected, content: null, Uncollected);
		await AssertInterruptedAsync(harness, other, "before the crash 2", report: null);
	}

	// The agent is still writing when Pyxie starts: what the folder holds until its container is gone is not what the round published.
	[Theory(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Restart_WhileAContainerStillWrites_LooksIntoTheOutputOnlyOnceItIsGone(bool collectedBefore)
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		await CollectAsync(harness, affected);
		if (!collectedBefore)
		{
			// The import had not ended. Compared with what the folder holds now, this receipt would look damaged.
			MediaCollection receipt = await MediaReceipt.ReadAsync(harness.ProjectFolder, affected.CardId, affected.RoundId, Token);
			await MediaReceipt.WriteAsync(harness.ProjectFolder, affected.RoundId, receipt with { Complete = false }, Token);
		}

		string media = Path.Combine(harness.OutputFolder(affected.CardId, SandboxRole.Worker), "media");
		string manifest = Path.Combine(media, "manifest.json");
		string finished = await File.ReadAllTextAsync(manifest, Token);
		await File.WriteAllTextAsync(manifest, "{\"version\":1,\"files\":[]}", Token);
		harness.Sandboxes.QuiesceFailure = cardId =>
		{
			if (cardId == affected.CardId)
			{
				File.WriteAllText(manifest, finished);
			}

			return null;
		};

		await RestartAsync(harness);

		await AssertInterruptedAsync(harness, affected, "before the crash 1", report: null);
		await AssertInterruptedAsync(harness, other, "before the crash 2", report: null);
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task Restart_WithACompleteReceiptAndContainersThatCannotBeRemoved_TakesTheReceiptAsItIs()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		await CollectAsync(harness, affected);
		harness.Sandboxes.QuiesceFailure = cardId => cardId == affected.CardId ? new SandboxException("docker rm failed.") : null;

		await RestartAsync(harness);

		await AssertInterruptedAsync(harness, affected, "before the crash 1", report: null);
		await AssertInterruptedAsync(harness, other, "before the crash 2", report: null);
	}

	// Without the container engine no round's processes can be ended, so the files wait for it instead of being given up.
	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task Restart_WhenTheContainerEngineDoesNotAnswer_LeavesTheRoundsOpenAndTriesAgain()
	{
		using CapturingLoggerProvider logs = new();
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1, configure: services => services.AddLogging(builder => builder.AddProvider(logs)));
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		await WriteReceiptAsync(harness, affected, "{}");
		harness.Sandboxes.QuiesceFailure = _ => new SandboxUnavailableException("Docker is not running.");

		await harness.StartOrchestratorAsync();
		await harness.WaitUntilAsync(() => Task.FromResult(logs.Count(LogLevel.Error, "left running by the previous run") > 0), "the recovery to fail", RuntimeTestTimeouts.Wait);
		Assert.All(await harness.GetBoardAsync(), card => Assert.True(card.History.IsRunning));

		harness.Sandboxes.QuiesceFailure = null;
		harness.NotifyCardsChanged();
		await harness.WaitUntilAsync(async () => !(await harness.GetBoardAsync()).Any(card => card.History.IsRunning), "the rounds left running to be interrupted", RuntimeTestTimeouts.Wait);

		await AssertInterruptedAsync(harness, affected, "before the crash 1", DamagedReceipts.Problem);
		await AssertInterruptedAsync(harness, other, "before the crash 2", report: null);
	}

	// Starting the pipeline needs the engine, so it stops and says why instead of looking as if it ran.
	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task StartPipeline_WhenTheContainerEngineDoesNotAnswerTheRecovery_StopsAndSaysWhy()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		harness.Sandboxes.QuiesceFailure = _ => new SandboxUnavailableException("Docker is not running.");

		await harness.StartPipelineAsync();
		await harness.WaitUntilAsync(() => Task.FromResult(!harness.Controller.IsRunning), "the pipeline to stop", RuntimeTestTimeouts.Wait);

		Assert.Equal("Docker is not running.", harness.Controller.StopReason);
		Assert.All(await harness.GetBoardAsync(), card => Assert.True(card.History.IsRunning));

		harness.Sandboxes.QuiesceFailure = null;
		await harness.StartPipelineAsync();
		await harness.WaitForLaneAsync(affected.CardId, CardLane.Complete, RuntimeTestTimeouts.Wait);
		await harness.WaitForLaneAsync(other.CardId, CardLane.Complete, RuntimeTestTimeouts.Wait);
	}

	// Neither needs anything from a container: the receipt has all there is, and gates publish nothing.
	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task Restart_WithNothingLeftToCollect_NeedsNoContainerEngine()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		await CollectAsync(harness, affected);
		await CollectAsync(harness, other);
		await harness.AddGateAsync("Passes");
		await using (AsyncServiceScope scope = harness.CreateScope())
		{
			PipelineWork gate = ResultAssert.Succeeded(await scope.ServiceProvider.GetRequiredService<ICardPipelineService>().RecordResultAsync(other.RoundId, RoundResult.Succeeded, new RoundReport("Done.", null), Token)) ?? throw new InvalidOperationException("No gate round.");
			string folder = harness.OutputFolder(other.CardId, SandboxRole.Gates);
			Directory.CreateDirectory(Path.Combine(folder, "media", "files"));
			await File.WriteAllTextAsync(Path.Combine(folder, "..", "media-round"), gate.RoundId.ToString(CultureInfo.InvariantCulture), Token);
			await File.WriteAllTextAsync(Path.Combine(folder, "media", "files", "a.txt"), "from a gate", Token);
			await File.WriteAllTextAsync(Path.Combine(folder, "media", "manifest.json"), "{\"version\":1,\"files\":[{\"path\":\"files/a.txt\",\"name\":\"a.txt\"}]}", Token);
		}

		harness.Sandboxes.QuiesceFailure = _ => new SandboxUnavailableException("Docker is not running.");

		await RestartAsync(harness);

		await AssertInterruptedAsync(harness, affected, "before the crash 1", report: null);
		CardRound gates = (await harness.GetHistoryAsync(other.CardId))[^1];
		Assert.Equal((RoundKind.Gate, RoundOutcome.Interrupted, null), (gates.Kind, gates.Outcome, gates.Report));
		Assert.DoesNotContain(await ListFilesAsync(harness, other.CardId), file => file.RoundId == gates.Id);
	}

	// Without the marker nobody knows whose files these are, and the round may have published them.
	[Theory(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	[InlineData("")]
	[InlineData("\0")]
	[InlineData(null)]
	public async Task Restart_WithADamagedOrMissingMarker_SaysThatFilesMayBeLost(string? marker)
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		File.Delete(Marker(harness, affected));
		if (marker is not null)
		{
			await File.WriteAllTextAsync(Marker(harness, affected), marker, Token);
		}

		await RestartAsync(harness);

		await AssertInterruptedAsync(harness, affected, content: null, Uncollected);
		await AssertInterruptedAsync(harness, other, "before the crash 2", report: null);
	}

	// Pyxie stopped before the round's sandbox was prepared.
	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task Restart_WithNoFolderForTheRound_HasNothingToSay()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		Directory.Delete(Path.GetFullPath(Path.Combine(harness.OutputFolder(affected.CardId, SandboxRole.Worker), "..")), recursive: true);

		await RestartAsync(harness);

		await AssertInterruptedAsync(harness, affected, content: null, report: null);
		await AssertInterruptedAsync(harness, other, "before the crash 2", report: null);
	}

	// Nothing vouches for a receipt without a seal, and what it should be compared with cannot be reached.
	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task Restart_WithACompleteReceiptWithoutASealAndContainersThatCannotBeRemoved_SaysThatFilesMayBeLost()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		(PipelineWork affected, PipelineWork other) = await LeaveTwoRunningAsync(harness, source);
		await WriteReceiptAsync(harness, affected, "{\"files\":[],\"problems\":[],\"complete\":true}");
		harness.Sandboxes.QuiesceFailure = cardId => cardId == affected.CardId ? new SandboxException("docker rm failed.") : null;

		await RestartAsync(harness);

		await AssertInterruptedAsync(harness, affected, content: null, Uncollected);
		await AssertInterruptedAsync(harness, other, "before the crash 2", report: null);
	}

	// A gate round collects nothing, so its receipt is first read when its result is recorded.
	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task ARunningRound_WithADamagedReceipt_IsRecordedAndTheCardGoesOn()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		await harness.ConnectRepositoryAsync(source);
		Agent worker = await harness.AddWorkerAsync("Worker", "--write", "feature.txt=hello", "--attach", harness.OutputFolder(1, SandboxRole.Worker), "shot.png", "pixels");
		await harness.AddGateAsync("Passes");
		WorkCard card = await harness.AddCardAsync("Card", worker);
		string staging = Path.GetDirectoryName(MediaPaths.Receipt(harness.ProjectFolder, 1)) ?? throw new InvalidOperationException("A receipt has a folder.");
		Directory.CreateDirectory(staging);
		await File.WriteAllTextAsync(MediaPaths.Receipt(harness.ProjectFolder, 1), "{}", Token);
		await File.WriteAllTextAsync(MediaPaths.Receipt(harness.ProjectFolder, 2), "{}", Token);

		await harness.StartPipelineAsync();
		await harness.WaitForLaneAsync(card.Id, CardLane.Complete, RuntimeTestTimeouts.Wait);

		IReadOnlyList<CardRound> rounds = await harness.GetHistoryAsync(card.Id);
		Assert.Equal("Work:Completed,Gate:Passed,Review:Skipped,Challenge:Skipped,Merge:Merged", RoundHistory.Describe(rounds));
		Assert.Equal([1, 2], rounds.Take(2).Select(round => round.Id));
		Assert.EndsWith($"Media:\n{DamagedReceipts.Problem}", rounds[0].Report, StringComparison.Ordinal);
		Assert.Equal("shot.png", Assert.Single(await ListFilesAsync(harness, card.Id)).Name);
	}

	// Each card has an open work round whose agent had published a file when Pyxie stopped.
	private static async Task<(PipelineWork Affected, PipelineWork Other)> LeaveTwoRunningAsync(RuntimeHarness harness, TempGitRepository source)
	{
		await harness.ConnectRepositoryAsync(source);
		Agent worker = await harness.AddWorkerAsync("Worker");
		await harness.AddCardAsync("Affected", worker);
		await harness.AddCardAsync("Other", worker);
		await using AsyncServiceScope scope = harness.CreateScope();
		ICardPipelineService pipeline = scope.ServiceProvider.GetRequiredService<ICardPipelineService>();
		PipelineWork affected = await pipeline.ClaimNextAsync(Token) ?? throw new InvalidOperationException("No work.");
		PipelineWork other = await pipeline.ClaimNextAsync(Token) ?? throw new InvalidOperationException("No work.");
		Assert.Equal((1, 1, 2, 2), (affected.CardId, affected.RoundId, other.CardId, other.RoundId));
		foreach (PipelineWork work in new[] { affected, other })
		{
			string media = Path.Combine(harness.OutputFolder(work.CardId, SandboxRole.Worker), "media");
			Directory.CreateDirectory(Path.Combine(media, "files"));
			await File.WriteAllTextAsync(Marker(harness, work), work.RoundId.ToString(CultureInfo.InvariantCulture), Token);
			await File.WriteAllTextAsync(Path.Combine(media, "files", "capture.txt"), $"before the crash {work.CardId}", Token);
			await File.WriteAllTextAsync(Path.Combine(media, "manifest.json"), "{\"version\":1,\"files\":[{\"path\":\"files/capture.txt\",\"name\":\"capture.txt\"}]}", Token);
		}

		return (affected, other);
	}

	private static async Task CollectAsync(RuntimeHarness harness, PipelineWork work)
	{
		await using AsyncServiceScope scope = harness.CreateScope();
		Project project = harness.OpenProject.Current ?? throw new InvalidOperationException("No project is open.");
		MediaCollection collected = await scope.ServiceProvider.GetRequiredService<RoundMedia>().CollectAsync(project, work.CardId, work.RoundId, harness.OutputFolder(work.CardId, SandboxRole.Worker), null, Token);
		Assert.Equal((true, 1, 0), (collected.Complete, collected.Files.Count, collected.Problems.Count));
	}

	private static string Marker(RuntimeHarness harness, PipelineWork work)
	{
		return Path.Combine(harness.OutputFolder(work.CardId, SandboxRole.Worker), "..", "media-round");
	}

	private static async Task WriteReceiptAsync(RuntimeHarness harness, PipelineWork work, string receipt)
	{
		string path = MediaPaths.Receipt(harness.ProjectFolder, work.RoundId);
		Directory.CreateDirectory(Path.GetDirectoryName(path) ?? harness.ProjectFolder);
		await File.WriteAllTextAsync(path, receipt, Token);
	}

	private static async Task RestartAsync(RuntimeHarness harness)
	{
		await harness.StartOrchestratorAsync();
		await harness.WaitUntilAsync(async () => !(await harness.GetBoardAsync()).Any(card => card.History.IsRunning), "the rounds left running to be interrupted", RuntimeTestTimeouts.Wait);
	}

	private static async Task AssertInterruptedAsync(RuntimeHarness harness, PipelineWork work, string? content, string? report)
	{
		CardRound round = Assert.Single(await harness.GetHistoryAsync(work.CardId));
		Assert.Equal((RoundOutcome.Interrupted, report), (round.Outcome, round.Report));
		IReadOnlyList<MediaFile> files = await ListFilesAsync(harness, work.CardId);
		if (content is null)
		{
			Assert.Empty(files);
			return;
		}

		MediaFile file = Assert.Single(files);
		Assert.Equal(work.RoundId, file.RoundId);
		Assert.Equal(content, await File.ReadAllTextAsync(MediaPaths.Object(harness.ProjectFolder, file.Id), Token));
	}

	private static async Task<IReadOnlyList<MediaFile>> ListFilesAsync(RuntimeHarness harness, int cardId)
	{
		await using AsyncServiceScope scope = harness.CreateScope();

		return ResultAssert.Succeeded(await scope.ServiceProvider.GetRequiredService<ICardMediaService>().ListAsync(harness.OpenProject.Current?.Id ?? 0, cardId, Token));
	}
}
