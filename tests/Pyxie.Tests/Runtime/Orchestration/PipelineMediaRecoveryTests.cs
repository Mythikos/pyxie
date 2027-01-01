using System.Globalization;

using Microsoft.Extensions.DependencyInjection;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Runtime.Media;
using Pyxie.Runtime.Processes;
using Pyxie.Runtime.Sandboxes;
using Pyxie.Runtime.Workspaces;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Orchestration;

public sealed class PipelineMediaRecoveryTests
{
	[Theory(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	[InlineData(RoundKind.Challenge)]
	[InlineData(RoundKind.ProofCheck)]
	public async Task Restart_ImportsWhatAnInterruptedChallengeOrProofCheckPublished(RoundKind kind)
	{
		CancellationToken token = TestContext.Current.CancellationToken;
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		await harness.ConnectRepositoryAsync(source);
		Agent worker = await harness.AddWorkerAsync("Worker");
		Agent reviewer = await harness.AddReviewerAsync("Reviewer");
		await harness.AddChallengerAsync("Challenger");
		WorkCard card = await harness.AddCardAsync("Left running", worker, reviewer);
		await using AsyncServiceScope scope = harness.CreateScope();
		ICardPipelineService pipeline = scope.ServiceProvider.GetRequiredService<ICardPipelineService>();
		PipelineWork work = await pipeline.ClaimNextAsync(token) ?? throw new InvalidOperationException("No work.");
		while (work.Kind != kind)
		{
			RoundResult result = work.Kind == RoundKind.Challenge ? RoundResult.Failed : RoundResult.Succeeded;
			work = ResultAssert.Succeeded(await pipeline.RecordResultAsync(work.RoundId, result, new RoundReport("noted", null) { Proof = result == RoundResult.Failed ? "the output of a run" : null }, token)) ?? throw new InvalidOperationException($"No {kind} round opened.");
		}

		string output = harness.OutputFolder(card.Id, SandboxRole.Review);
		Directory.CreateDirectory(Path.Combine(output, "media", "files"));
		await File.WriteAllTextAsync(Path.Combine(output, "..", "media-round"), work.RoundId.ToString(CultureInfo.InvariantCulture), token);
		await File.WriteAllTextAsync(Path.Combine(output, "media", "files", "repro.sh"), "exit 1", token);
		await File.WriteAllTextAsync(Path.Combine(output, "media", "manifest.json"), "{\"version\":1,\"files\":[{\"path\":\"files/repro.sh\",\"name\":\"repro.sh\"}]}", token);

		await harness.StartOrchestratorAsync();
		await harness.WaitUntilAsync(async () => !(await harness.GetBoardAsync()).Any(item => item.History.IsRunning), "interrupted media recovery", RuntimeTestTimeouts.Wait);

		MediaFile file = Assert.Single(ResultAssert.Succeeded(await scope.ServiceProvider.GetRequiredService<ICardMediaService>().ListAsync(harness.OpenProject.Current?.Id ?? 0, card.Id, token)));
		Assert.Equal(("repro.sh", work.RoundId), (file.Name, file.RoundId));
		Assert.Equal((kind, RoundOutcome.Interrupted), ((await harness.GetHistoryAsync(card.Id))[^1].Kind, (await harness.GetHistoryAsync(card.Id))[^1].Outcome));
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task Restart_KeepsWhatTheInterruptedRoundWasNotGiven()
	{
		CancellationToken token = TestContext.Current.CancellationToken;
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		await harness.ConnectRepositoryAsync(source);
		WorkCard card = await harness.AddCardAsync("Left running", await harness.AddWorkerAsync("Worker"));
		await using AsyncServiceScope scope = harness.CreateScope();
		ICardPipelineService pipeline = scope.ServiceProvider.GetRequiredService<ICardPipelineService>();
		PipelineWork first = await pipeline.ClaimNextAsync(token) ?? throw new InvalidOperationException("No work.");
		MediaFile lost = new() { Id = Guid.NewGuid(), CardId = card.Id, RoundId = first.RoundId, PublicationKey = "files/shot.png", Name = "shot.png", Length = 1, Sha256 = new string('A', 64), CreatedUtc = DateTime.UtcNow };
		ResultAssert.Succeeded(await pipeline.InterruptAsync(first.RoundId, new RoundReport("Stopped", null) { Media = [lost] }, token));
		PipelineWork left = await pipeline.ClaimNextAsync(token) ?? throw new InvalidOperationException("No work.");
		string folder = WorkspaceLayout.SandboxFolder(harness.ProjectFolder, card.Id, "work");
		SandboxSpec spec = new("left", "test", "test", card.Id, SandboxRole.Worker, Path.Combine(folder, "in"), Path.Combine(folder, "out"));
		await using LocalSandbox sandbox = new(scope.ServiceProvider.GetRequiredService<ProcessRunner>(), spec, Path.Combine(folder, "left"));
		Project project = harness.OpenProject.Current ?? throw new InvalidOperationException("No project is open.");
		await scope.ServiceProvider.GetRequiredService<RoundMedia>().HandInAsync(project, left.RoundId, left.Kind, sandbox, token);

		await harness.StartOrchestratorAsync();
		await harness.WaitUntilAsync(async () => !(await harness.GetBoardAsync()).Any(item => item.History.IsRunning), "the round left running to be interrupted", RuntimeTestTimeouts.Wait);

		CardRound round = (await harness.GetHistoryAsync(card.Id))[^1];
		Assert.Equal((RoundOutcome.Interrupted, "Not supplied to this round, because the stored file is missing or changed: 'shot.png' from round 1."), (round.Outcome, round.Report));
	}

	[Theory(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Restart_ImportsOnlyTheInterruptedRoundsOwnPublishedOutput(bool matchingRound)
	{
		CancellationToken token = TestContext.Current.CancellationToken;
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		await harness.ConnectRepositoryAsync(source);
		Agent worker = await harness.AddWorkerAsync("Worker");
		WorkCard card = await harness.AddCardAsync("Left running", worker);
		await using AsyncServiceScope scope = harness.CreateScope();
		PipelineWork work = await scope.ServiceProvider.GetRequiredService<ICardPipelineService>().ClaimNextAsync(token) ?? throw new InvalidOperationException("No work.");
		string folder = WorkspaceLayout.SandboxFolder(harness.ProjectFolder, card.Id, "work");
		string media = Path.Combine(folder, "out", "media");
		Directory.CreateDirectory(Path.Combine(media, "files"));
		await File.WriteAllTextAsync(Path.Combine(folder, "media-round"), (matchingRound ? work.RoundId : work.RoundId + 1).ToString(CultureInfo.InvariantCulture), token);
		await File.WriteAllTextAsync(Path.Combine(media, "files", "capture.txt"), "before the crash", token);
		await File.WriteAllTextAsync(Path.Combine(media, "manifest.json"), "{\"version\":1,\"files\":[{\"path\":\"files/capture.txt\",\"name\":\"capture.txt\"}]}", token);
		await harness.StartOrchestratorAsync();
		await harness.WaitUntilAsync(async () => !(await harness.GetBoardAsync()).Any(item => item.History.IsRunning), "interrupted media recovery", RuntimeTestTimeouts.Wait);
		IReadOnlyList<MediaFile> files = ResultAssert.Succeeded(await scope.ServiceProvider.GetRequiredService<ICardMediaService>().ListAsync(harness.OpenProject.Current?.Id ?? 0, card.Id, token));
		if (matchingRound)
		{
			MediaFile file = Assert.Single(files);
			Assert.Equal(work.RoundId, file.RoundId);
			Assert.Equal("before the crash", await File.ReadAllTextAsync(MediaPaths.Object(harness.ProjectFolder, file.Id), token));
		}
		else
		{
			Assert.Empty(files);
		}
		await harness.StopOrchestratorAsync();
	}
}
