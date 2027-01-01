using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services;
using Pyxie.Runtime.Media;
using Pyxie.Runtime.Sandboxes;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Orchestration;

/// <summary>Files published around a challenge reach the agents that need them: the challenger's proof files reach the reviewer and the worker, and nothing the reviewer published reaches the challenger, which judges the work for itself.</summary>
public sealed class PipelineOrchestratorChallengeMediaTests
{
	private const int CardId = 1;

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task AcrossAnUpheldChallenge_EachRoundIsHandedOnlyTheFilesItMaySee()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		await harness.ConnectRepositoryAsync(source);
		string output = harness.OutputFolder(CardId, SandboxRole.Review);
		string script = await harness.WriteScriptAsync(["--attach", output, "review.txt", "looks good", "--outcome", "approved"], ["--attach", output, "ruling.txt", "ran it", "--outcome", "upheld", "--note", "reproduced"], ["--outcome", "approved"]);
		Agent worker = await harness.AddWorkerAsync("Worker", "--write", "feature.txt=hello");
		Agent reviewer = await harness.AddAgentAsync(FakeHarnessAgent.ScriptInput("Reviewer", HarnessKind.Other, canWork: false, canReview: true, script));
		await harness.AddScriptedChallengerAsync("Challenger", ["--attach", output, "repro.sh", "exit 1", "--outcome", "challenged", "--note", "it breaks", "--proof", "see repro.sh"], ["--outcome", "held"]);
		WorkCard card = await harness.AddCardAsync("Card", worker, reviewer);
		Assert.Equal(CardId, card.Id);

		await harness.StartPipelineAsync();
		await harness.WaitForLaneAsync(card.Id, CardLane.Complete, RuntimeTestTimeouts.Wait);

		IReadOnlyList<CardRound> rounds = await harness.GetHistoryAsync(card.Id);
		Assert.Equal("Work:Completed,Gate:Skipped,Review:Approved,Challenge:Challenged,ProofCheck:Upheld,Work:Completed,Gate:Skipped,Review:Approved,Challenge:Held,Merge:Merged", RoundHistory.Describe(rounds));
		Assert.Empty(await InputNamesAsync(harness, rounds[3]));
		Assert.Equal(["repro.sh", "review.txt"], await InputNamesAsync(harness, rounds[4]));
		Assert.Equal(["repro.sh", "review.txt", "ruling.txt"], await InputNamesAsync(harness, rounds[5]));
		Assert.Equal(["repro.sh", "review.txt", "ruling.txt"], await InputNamesAsync(harness, rounds[7]));

		// The challenger gets its own earlier proof back, and still nothing of the reviewer's.
		Assert.Equal(["repro.sh"], await InputNamesAsync(harness, rounds[8]));
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task TheSandboxOfAProofCheck_HoldsTheProofFileAsTheChallengerPublishedIt()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		await harness.ConnectRepositoryAsync(source);
		string output = harness.OutputFolder(CardId, SandboxRole.Review);
		string script = await harness.WriteScriptAsync(["--outcome", "approved"], ["--outcome", "blocked", "--note", "needs a person"]);
		Agent worker = await harness.AddWorkerAsync("Worker", "--write", "feature.txt=hello");
		Agent reviewer = await harness.AddAgentAsync(FakeHarnessAgent.ScriptInput("Reviewer", HarnessKind.Other, canWork: false, canReview: true, script));
		await harness.AddChallengerAsync("Challenger", "--attach", output, "repro.sh", "exit 1", "--outcome", "challenged", "--note", "it breaks", "--proof", "see repro.sh");
		WorkCard card = await harness.AddCardAsync("Card", worker, reviewer);
		Assert.Equal(CardId, card.Id);

		// A blocked proof check stops the card, so what the round was handed is still in its input folder.
		await harness.StartPipelineAsync();
		await harness.WaitForStoppedAsync(card.Id, RuntimeTestTimeouts.Wait);
		IReadOnlyList<CardRound> rounds = await harness.GetHistoryAsync(card.Id);
		Assert.Equal("Work:Completed,Gate:Skipped,Review:Approved,Challenge:Challenged,ProofCheck:Blocked", RoundHistory.Describe(rounds));

		string media = Path.Combine(output, "..", "in", "media");
		using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(media, "manifest.json"), Token));
		JsonElement file = Assert.Single(manifest.RootElement.GetProperty("files").EnumerateArray().ToArray());
		Assert.Equal("repro.sh", file.GetProperty("name").GetString());
		Assert.Equal($"Agent output from round {rounds[3].Sequence}", file.GetProperty("source").GetString());
		Assert.Equal("exit 1", await File.ReadAllTextAsync(Path.Combine(media, file.GetProperty("path").GetString() ?? string.Empty), Token));
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task AfterTheStoredProofFileIsLost_TheCardStillFinishesAndEveryRoundThatMissedItSaysSo()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		await harness.ConnectRepositoryAsync(source);
		string output = harness.OutputFolder(CardId, SandboxRole.Review);
		string script = await harness.WriteScriptAsync(["--outcome", "approved"], ["--outcome", "blocked", "--note", "needs a person"], ["--outcome", "upheld", "--note", "reproduced", "--report", "the ruling"], ["--outcome", "approved"]);
		Agent worker = await harness.AddWorkerAsync("Worker", "--write", "feature.txt=hello");
		Agent reviewer = await harness.AddAgentAsync(FakeHarnessAgent.ScriptInput("Reviewer", HarnessKind.Other, canWork: false, canReview: true, script));
		await harness.AddScriptedChallengerAsync("Challenger", ["--attach", output, "repro.sh", "exit 1", "--outcome", "challenged", "--note", "it breaks", "--proof", "see repro.sh"], ["--outcome", "held"]);
		WorkCard card = await harness.AddCardAsync("Card", worker, reviewer);
		await harness.StartPipelineAsync();
		await harness.WaitForStoppedAsync(card.Id, RuntimeTestTimeouts.Wait);

		await using (ProjectDbContext context = await harness.ContextFactory.CreateDbContextAsync(Token))
		{
			File.Delete(MediaPaths.Object(harness.ProjectFolder, (await context.MediaFiles.SingleAsync(Token)).Id));
		}

		await using (AsyncServiceScope scope = harness.CreateScope())
		{
			ResultAssert.Succeeded(await scope.ServiceProvider.GetRequiredService<ICardService>().RetryAsync(card.Id, Token));
		}

		harness.NotifyCardsChanged();
		await harness.WaitForLaneAsync(card.Id, CardLane.Complete, RuntimeTestTimeouts.Wait);

		IReadOnlyList<CardRound> rounds = await harness.GetHistoryAsync(card.Id);
		Assert.Equal("Work:Completed,Gate:Skipped,Review:Approved,Challenge:Challenged,ProofCheck:Blocked,ProofCheck:Upheld,Work:Completed,Gate:Skipped,Review:Approved,Challenge:Held,Merge:Merged", RoundHistory.Describe(rounds));
		string missing = $"Media:\nNot supplied to this round, because the stored file is missing or changed: 'repro.sh' from round {rounds[3].Sequence}.";
		Assert.Equal("the ruling\n\n" + missing, rounds[5].Report);
		Assert.All([rounds[6], rounds[8], rounds[9]], round => Assert.Equal(missing, round.Report));
	}

	// The challenger's file is refused, or cannot even be looked for because the round's receipt is held by another program. Either way the finding stands, and the reviewer is told what a file the manifest does not mention means.
	[Theory(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	[InlineData(false)]
	[InlineData(true)]
	public async Task AProofFileThatCouldNotBeCollected_LeavesTheFindingToAProofCheckWhoseManifestDoesNotMentionIt(bool receiptIsHeld)
	{
		const int challengeRoundId = 4;
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		await harness.ConnectRepositoryAsync(source);
		string output = harness.OutputFolder(CardId, SandboxRole.Review);
		string script = await harness.WriteScriptAsync(["--outcome", "approved"], ["--outcome", "blocked", "--note", "needs a person"]);
		Agent worker = await harness.AddWorkerAsync("Worker", "--write", "feature.txt=hello");
		Agent reviewer = await harness.AddAgentAsync(FakeHarnessAgent.ScriptInput("Reviewer", HarnessKind.Other, canWork: false, canReview: true, script));
		string refused = JsonSerializer.Serialize(new { version = 1, files = new[] { new { path = "files/gone.sh", name = "repro.sh" } } });
		string[] attaching = receiptIsHeld ? ["--attach", output, "repro.sh", "exit 1"] : ["--write", $"{Path.Combine(output, "media", "manifest.json")}={refused}"];
		await harness.AddChallengerAsync("Challenger", [.. attaching, "--outcome", "challenged", "--note", "it breaks", "--proof", "see repro.sh"]);
		WorkCard card = await harness.AddCardAsync("Card", worker, reviewer);
		string receipt = MediaPaths.Receipt(harness.ProjectFolder, challengeRoundId);
		Directory.CreateDirectory(Path.GetDirectoryName(receipt) ?? harness.ProjectFolder);
		await using FileStream? held = receiptIsHeld ? new FileStream(receipt, FileMode.Create, FileAccess.ReadWrite, FileShare.None) : null;

		await harness.StartPipelineAsync();
		await harness.WaitForStoppedAsync(card.Id, RuntimeTestTimeouts.Wait);

		IReadOnlyList<CardRound> rounds = await harness.GetHistoryAsync(card.Id);
		Assert.Equal("Work:Completed,Gate:Skipped,Review:Approved,Challenge:Challenged,ProofCheck:Blocked", RoundHistory.Describe(rounds));
		Assert.Equal((challengeRoundId, "see repro.sh"), (rounds[3].Id, rounds[3].Proof));
		string problem = receiptIsHeld ? "This round's files could not all be collected." : "'repro.sh' could not be attached: ";
		Assert.Contains("Media:\n" + problem, rounds[3].Report, StringComparison.Ordinal);
		Assert.Contains(problem, rounds[4].Briefing, StringComparison.Ordinal);
		Assert.Contains("or does not mention it at all", rounds[4].Briefing, StringComparison.Ordinal);
		Assert.DoesNotContain("repro.sh", await File.ReadAllTextAsync(Path.Combine(output, "..", "in", "media", "manifest.json"), Token), StringComparison.Ordinal);
	}

	private static async Task<IReadOnlyList<string>> InputNamesAsync(RuntimeHarness harness, CardRound round)
	{
		await using ProjectDbContext context = await harness.ContextFactory.CreateDbContextAsync(Token);

		return await context.RoundMediaInputs.AsNoTracking().Where(input => input.RoundId == round.Id).Select(input => input.File.Name).OrderBy(name => name).ToListAsync(Token);
	}
}
