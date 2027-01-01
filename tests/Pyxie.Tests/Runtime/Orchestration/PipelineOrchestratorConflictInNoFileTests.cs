using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Tests.Runtime.Git;
using Pyxie.Tests.Runtime.Processes;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Orchestration;

/// <summary>A card splits a folder in two while the target branch gains a file in it. git reports a conflict that is in no file, so there is nothing to edit, and what it left can be right as it is. Whoever resolves it can finish the merge, the gates check the result, and the next merge round lands it: the card does not meet the same conflict again.</summary>
public sealed class PipelineOrchestratorConflictInNoFileTests
{
	private static readonly string[] s_splitFolder = [.. SplitFolder.Moves.SelectMany(move => new[] { "--git", string.Join(' ', move) })];

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task WithAMergeAgentThatKeepsTheMergeAsGitLeftIt_TheCardIsMerged()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await SplitFolder.AddAsync(source);
		await using RuntimeHarness harness = new(workers: 1, roundTimeoutMinutes: 2);
		await harness.ConnectRepositoryAsync(source);
		await harness.AddGateAsync("Check", "--exit", "0");
		await harness.AddMergerAsync("Merger", "--outcome", "resolved");
		string started = Path.Combine(harness.ScriptsFolder, "started");
		string release = Path.Combine(harness.ScriptsFolder, "release");
		Agent worker = await harness.AddWorkerAsync("Worker", ["--record", started, "--wait-for", release, .. s_splitFolder]);

		IReadOnlyList<CardRound> rounds = await RunAsync(harness, worker, started, release);

		Assert.Equal("Work:Completed,Gate:Passed,Review:Skipped,Challenge:Skipped,Merge:Conflicted,Resolve:Resolved,Gate:Passed,Review:Skipped,Challenge:Skipped,Merge:Merged", RoundHistory.Describe(rounds));
		AssertConflict(rounds);
		await AssertLandedAsync(harness);
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task WithoutAMergeAgent_TheWorkerMergesAndTheCardIsMerged()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await SplitFolder.AddAsync(source);
		await using RuntimeHarness harness = new(workers: 1, roundTimeoutMinutes: 2);
		await harness.ConnectRepositoryAsync(source);
		await harness.AddGateAsync("Check", "--exit", "0");
		string started = Path.Combine(harness.ScriptsFolder, "started");
		string release = Path.Combine(harness.ScriptsFolder, "release");

		// The second run merges the way a person who wants the file where it is would: git is told not to look for where folders went.
		string script = await harness.WriteScriptAsync(["--record", started, "--wait-for", release, .. s_splitFolder], ["--git", "-c merge.directoryRenames=false merge --no-edit main"]);
		Agent worker = await harness.AddAgentAsync(FakeHarnessAgent.ScriptInput("Worker", HarnessKind.Other, canWork: true, canReview: false, script));

		IReadOnlyList<CardRound> rounds = await RunAsync(harness, worker, started, release);

		Assert.Equal("Work:Completed,Gate:Passed,Review:Skipped,Challenge:Skipped,Merge:Conflicted,Work:Completed,Gate:Passed,Review:Skipped,Challenge:Skipped,Merge:Merged", RoundHistory.Describe(rounds));
		AssertConflict(rounds);
		await AssertLandedAsync(harness);
	}

	// The worker waits until the target branch has moved on, so its branch is certain to start before the file is there.
	private static async Task<IReadOnlyList<CardRound>> RunAsync(RuntimeHarness harness, Agent worker, string started, string release)
	{
		WorkCard card = await harness.AddCardAsync("Split the folder", worker);
		await harness.StartPipelineAsync();
		await ChildProcessProbe.WaitForFileAsync(started, "the worker to start");
		await using (ClonedRepository person = await ClonedRepository.CreateAsync(harness.Clone))
		{
			await person.CommitFileAsync(SplitFolder.AddedFile, "added to the folder");
			await person.PushAsync("main");
		}

		await File.WriteAllTextAsync(release, "go", Token);
		await harness.WaitForLaneAsync(card.Id, CardLane.Complete, RuntimeTestTimeouts.Wait);
		await harness.StopOrchestratorAsync();

		return await harness.GetHistoryAsync(card.Id);
	}

	private static void AssertConflict(IReadOnlyList<CardRound> rounds)
	{
		CardRound conflicted = rounds.Single(round => round.Outcome == RoundOutcome.Conflicted);
		Assert.EndsWith(" conflicts, but in no file: git cannot tell how to combine the changes.", conflicted.Note, StringComparison.Ordinal);
		Assert.Contains("- CONFLICT (directory rename split): ", conflicted.Report, StringComparison.Ordinal);

		// Whoever resolves it is told what git said.
		string briefing = rounds.First(round => round.Sequence > conflicted.Sequence).Briefing ?? string.Empty;
		Assert.Contains("- CONFLICT (directory rename split): ", briefing, StringComparison.Ordinal);
	}

	private static async Task AssertLandedAsync(RuntimeHarness harness)
	{
		Assert.Equal("added to the folder", await harness.Clone.ReadFileAtAsync("main", SplitFolder.AddedFile));
		Assert.NotNull(await harness.Clone.ReadFileAtAsync("main", "left/file-1.txt"));
		Assert.NotNull(await harness.Clone.ReadFileAtAsync("main", "right/file-4.txt"));
	}
}
