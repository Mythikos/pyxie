using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Runtime.Media;
using Pyxie.Runtime.Sandboxes;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Orchestration;

/// <summary>A round that fails, is stopped, or has its result refused still says which files it was not given and what it found.</summary>
public sealed class PipelineOrchestratorRoundReportTests
{
	private const int CardId = 1;
	private const string NotSupplied = "Not supplied to this round, because the stored file is missing or changed: 'shot.png' from round 1.";

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task ARoundEndedByASandboxFailure_SaysWhatFailedFirstAndThenWhatHappenedToItsMedia()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);

		// The agent finishes, but Pyxie cannot commit in a repository it made bare, and what it published is not a manifest.
		await StopWithALostFileAsync(harness, source, output => ["--write", $"{Path.Combine(output, "media", "manifest.json")}=nonsense", "--git", "config core.bare true"]);
		CardRound round = await RunAgainAsync(harness, RoundOutcome.Blocked);

		Assert.NotNull(round.Note);
		Assert.StartsWith("git add failed in the sandbox", round.Note, StringComparison.Ordinal);
		Assert.StartsWith($"{round.Note}\n\nMedia:\n{NotSupplied}\nMedia could not be collected: ", round.Report, StringComparison.Ordinal);
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task ARoundEndedByAnUnexpectedException_KeepsTheExceptionAndWhatItWasNotGiven()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		await StopWithALostFileAsync(harness, source, _ => []);

		// A folder where the briefing goes makes writing it fail in a way nothing expects.
		string briefing = Path.Combine(harness.WorkerRepository(CardId), PipelineContract.BriefingFile);
		File.Delete(briefing);
		Directory.CreateDirectory(briefing);
		CardRound round = await RunAgainAsync(harness, RoundOutcome.Errored);

		Assert.StartsWith("Pyxie failed while running the round: ", round.Note, StringComparison.Ordinal);
		Assert.StartsWith(typeof(UnauthorizedAccessException).FullName ?? string.Empty, round.Report, StringComparison.Ordinal);
		Assert.EndsWith($"\n\nMedia:\n{NotSupplied}", round.Report, StringComparison.Ordinal);
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task ARoundThePipelineStopped_StillSaysWhatItWasNotGiven()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		string started = Path.Combine(harness.ScriptsFolder, "started.jsonl");
		await StopWithALostFileAsync(harness, source, _ => ["--record", started, "--sleep", "60000"]);
		await RetryAsync(harness);
		await harness.WaitUntilAsync(() => Task.FromResult(File.Exists(started)), "the second round's agent to start", RuntimeTestTimeouts.Wait);

		harness.Controller.Stop();
		await harness.WaitForCardAsync(CardId, card => !card.History.IsRunning, "the round to be interrupted", RuntimeTestTimeouts.Wait);

		CardRound round = (await harness.GetHistoryAsync(CardId))[^1];
		Assert.Equal((RoundOutcome.Interrupted, NotSupplied), (round.Outcome, round.Report));
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task AProvenFindingThatCannotBeRecorded_BlocksTheCardWithTheFindingTheProofAndTheFilesKept()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1, configure: services =>
		{
			services.AddScoped<CardPipelineService>();
			services.Replace(ServiceDescriptor.Scoped<ICardPipelineService>(provider => new ProofRefusingPipelineService(provider.GetRequiredService<CardPipelineService>())));
		});
		await harness.ConnectRepositoryAsync(source);
		Agent worker = await harness.AddWorkerAsync("Worker", "--write", "feature.txt=hello");
		await harness.AddChallengerAsync("Challenger", "--attach", harness.OutputFolder(CardId, SandboxRole.Review), "repro.sh", "exit 1", "--outcome", "challenged", "--note", "it breaks", "--report", "the finding", "--proof", "see repro.sh");
		WorkCard card = await harness.AddCardAsync("Card", worker);
		Assert.Equal(CardId, card.Id);

		await harness.StartPipelineAsync();
		await harness.WaitForStoppedAsync(card.Id, RuntimeTestTimeouts.Wait);

		CardRound round = (await harness.GetHistoryAsync(card.Id))[^1];
		Assert.Equal((RoundKind.Challenge, RoundOutcome.Blocked), (round.Kind, round.Outcome));
		Assert.Equal($"Pyxie could not record the round's result: {ProofRefusingPipelineService.Refusal}", round.Note);
		Assert.Equal("it breaks\n\nthe finding\n\nThe proof of the finding:\n\nsee repro.sh", round.Report);
		Assert.Null(round.Proof);
		await using ProjectDbContext context = await harness.ContextFactory.CreateDbContextAsync(Token);
		MediaFile file = await context.MediaFiles.SingleAsync(Token);
		Assert.Equal(("repro.sh", round.Id), (file.Name, file.RoundId));
	}

	// A card stopped after a work round whose published file is gone from storage, so the next round is not given it. Its worker then runs with the arguments the test chose.
	private static async Task StopWithALostFileAsync(RuntimeHarness harness, TempGitRepository source, Func<string, string[]> nextRun)
	{
		await harness.ConnectRepositoryAsync(source);
		string output = harness.OutputFolder(CardId, SandboxRole.Worker);
		string script = await harness.WriteScriptAsync(["--attach", output, "shot.png", "pixels", "--outcome", "blocked", "--note", "needs a person"], nextRun(output));
		Agent worker = await harness.AddAgentAsync(FakeHarnessAgent.ScriptInput("Worker", HarnessKind.Other, canWork: true, canReview: false, script));
		WorkCard card = await harness.AddCardAsync("Card", worker, attemptLimit: 1);
		Assert.Equal(CardId, card.Id);
		await harness.StartPipelineAsync();
		await harness.WaitForStoppedAsync(card.Id, RuntimeTestTimeouts.Wait);

		await using ProjectDbContext context = await harness.ContextFactory.CreateDbContextAsync(Token);
		File.Delete(MediaPaths.Object(harness.ProjectFolder, (await context.MediaFiles.SingleAsync(Token)).Id));
	}

	private static async Task RetryAsync(RuntimeHarness harness)
	{
		await using AsyncServiceScope scope = harness.CreateScope();
		ResultAssert.Succeeded(await scope.ServiceProvider.GetRequiredService<ICardService>().RetryAsync(CardId, Token));
		harness.NotifyCardsChanged();
	}

	private static async Task<CardRound> RunAgainAsync(RuntimeHarness harness, RoundOutcome expected)
	{
		await RetryAsync(harness);
		await harness.WaitForCardAsync(CardId, card => card.Card.State == CardState.Error && card.History.WorkRounds == 2, "the second round to stop the card", RuntimeTestTimeouts.Wait);
		IReadOnlyList<CardRound> rounds = await harness.GetHistoryAsync(CardId);
		Assert.Equal($"Work:Blocked,Work:{expected}", RoundHistory.Describe(rounds));

		return rounds[1];
	}
}
