using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Persistence;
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

	private static async Task<IReadOnlyList<string>> InputNamesAsync(RuntimeHarness harness, CardRound round)
	{
		await using ProjectDbContext context = await harness.ContextFactory.CreateDbContextAsync(Token);

		return await context.RoundMediaInputs.AsNoTracking().Where(input => input.RoundId == round.Id).Select(input => input.File.Name).OrderBy(name => name).ToListAsync(Token);
	}
}
