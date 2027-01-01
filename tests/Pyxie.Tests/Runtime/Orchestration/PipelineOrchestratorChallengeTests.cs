using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Data.Services.ReadModels;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Orchestration;

/// <summary>Whole card runs with a challenger: what each way a challenge can end does to the card, in the order the real pipeline runs it, with every outcome explained in the card's history.</summary>
public sealed class PipelineOrchestratorChallengeTests
{
	private const string Finding = "an empty name crashes the form";
	private const string FindingReport = "Saving without a name throws.";
	private const string Proof = "name= ./save.sh prints NullReference";
	private const string ReviewNote = "the reviewer liked the naming";

	[Theory(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	[InlineData("held", null, RoundOutcome.Held, null)]
	[InlineData("held", "tried empty names", RoundOutcome.Held, "tried empty names")]
	[InlineData("declined", "only a comment changed", RoundOutcome.Declined, "only a comment changed")]
	[InlineData("challenged", Finding, RoundOutcome.Unproven, Finding)]
	public async Task AChallengeThatProvesNothing_IsRecordedAndTheCardMergesInTheSameAttempt(string word, string? note, RoundOutcome outcome, string? recordedNote)
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = await ConnectAsync(source);
		string[] arguments = note is null ? ["--outcome", word] : ["--outcome", word, "--note", note];
		await harness.AddChallengerAsync("Challenger", arguments);
		WorkCard card = await harness.AddCardAsync("Card", await AddWorkerAsync(harness), await AddReviewerAsync(harness, ["--outcome", "approved"]));

		IReadOnlyList<CardRound> rounds = await RunToCompleteAsync(harness, card);

		Assert.Equal($"Work:Completed,Gate:Skipped,Review:Approved,Challenge:{outcome},Merge:Merged", RoundHistory.Describe(rounds));
		Assert.All(rounds, round => Assert.Equal(1, round.Attempt));
		Assert.Equal(("Challenger", recordedNote), (rounds[3].Agent?.Name, rounds[3].Note));

		// Shutting the orchestrator down waits for the merged card's workspace to be removed, so git is quiet when the hub is read.
		await harness.StopOrchestratorAsync();
		Assert.Equal("first", await harness.Clone.ReadFileAtAsync("main", "feature.txt"));
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task DecliningACardThatIsAlwaysChallenged_IsAnErrorThatUsesAnAttemptAndTheChallengeRunsAgain()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = await ConnectAsync(source);
		await harness.AddScriptedChallengerAsync("Challenger", ["--outcome", "declined", "--note", "looks fine to me"], ["--outcome", "held"]);
		WorkCard card = await harness.AddCardAsync("Card", await AddWorkerAsync(harness), await AddReviewerAsync(harness, ["--outcome", "approved"]), challenge: CardChallenge.Always);

		IReadOnlyList<CardRound> rounds = await RunToCompleteAsync(harness, card);

		Assert.Equal("Work:Completed,Gate:Skipped,Review:Approved,Challenge:Errored,Challenge:Held,Merge:Merged", RoundHistory.Describe(rounds));
		Assert.Equal([1, 1, 1, 1, 2, 2], rounds.Select(round => round.Attempt));
		Assert.Equal(PipelineWork.CannotDeclineNote, rounds[3].Note);
		Assert.Contains("looks fine to me", rounds[3].Report, StringComparison.Ordinal);
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task DecliningACardThatIsAlwaysChallengedOnItsLastAttempt_StopsItUnmerged()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = await ConnectAsync(source);
		await harness.AddChallengerAsync("Challenger", "--outcome", "declined");
		WorkCard card = await harness.AddCardAsync("Card", await AddWorkerAsync(harness), attemptLimit: 1, challenge: CardChallenge.Always);

		await harness.StartPipelineAsync();
		BoardCard stopped = await harness.WaitForStoppedAsync(card.Id, RuntimeTestTimeouts.Wait);

		Assert.Equal("Work:Completed,Gate:Skipped,Review:Skipped,Challenge:Errored", RoundHistory.Describe(await harness.GetHistoryAsync(card.Id)));
		Assert.Equal(RoundKind.Challenge, stopped.Card.ResumeRound);
		Assert.Contains(PipelineWork.CannotDeclineNote, stopped.History.StopReason, StringComparison.Ordinal);
		Assert.Null(await harness.Clone.ReadFileAtAsync("main", "feature.txt"));
	}

	[Theory(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	[InlineData("\"proof\": null, \"Proof\": \"reproduction steps\"")]
	[InlineData("\"proof\": \"reproduction steps\", \"Proof\": null")]
	[InlineData("\"proof\": \"reproduction steps\", \"proof\": \"reproduction steps\"")]
	public async Task AResultThatGivesTheProofTwiceOnACardThatIsAlwaysChallenged_IsAnErrorThatUsesTheAttemptAndNothingIsMerged(string proofs)
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = await ConnectAsync(source);
		await harness.AddChallengerAsync("Challenger", "--raw-result", $"{{\"outcome\": \"challenged\", \"note\": \"broken\", {proofs}}}");
		WorkCard card = await harness.AddCardAsync("Card", await AddWorkerAsync(harness), await AddReviewerAsync(harness, ["--outcome", "approved"]), attemptLimit: 2, challenge: CardChallenge.Always);

		await harness.StartPipelineAsync();
		await harness.WaitForStoppedAsync(card.Id, RuntimeTestTimeouts.Wait);

		IReadOnlyList<CardRound> rounds = await harness.GetHistoryAsync(card.Id);
		Assert.Equal("Work:Completed,Gate:Skipped,Review:Approved,Challenge:Errored,Challenge:Errored", RoundHistory.Describe(rounds));
		Assert.Equal([1, 1, 1, 1, 2], rounds.Select(round => round.Attempt));
		Assert.All(rounds.Skip(3), round => Assert.Equal($"{PipelineContract.ResultFile} has \"proof\" more than once.", round.Note));
		Assert.Null(await harness.Clone.ReadFileAtAsync("main", "feature.txt"));
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task AProofTheReviewerDismisses_IsRecordedAndTheCardMergesInTheSameAttempt()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = await ConnectAsync(source);
		await harness.AddChallengerAsync("Challenger", "--outcome", "challenged", "--note", Finding, "--report", FindingReport, "--proof", Proof);
		WorkCard card = await harness.AddCardAsync("Card", await AddWorkerAsync(harness), await AddReviewerAsync(harness, ["--outcome", "approved"], ["--outcome", "dismissed", "--note", "the form never sends an empty name"]));

		IReadOnlyList<CardRound> rounds = await RunToCompleteAsync(harness, card);

		Assert.Equal("Work:Completed,Gate:Skipped,Review:Approved,Challenge:Challenged,ProofCheck:Dismissed,Merge:Merged", RoundHistory.Describe(rounds));
		Assert.All(rounds, round => Assert.Equal(1, round.Attempt));
		Assert.Equal((Finding, FindingReport, Proof), (rounds[3].Note, rounds[3].Report, rounds[3].Proof));
		Assert.Equal(("Reviewer", "the form never sends an empty name"), (rounds[4].Agent?.Name, rounds[4].Note));
		Assert.Contains(FindingReport, rounds[4].Briefing, StringComparison.Ordinal);
		Assert.Contains(Proof, rounds[4].Briefing, StringComparison.Ordinal);
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task AProofTheReviewerUpholds_SendsTheCardBackAndTheFixIsReviewedAndChallengedBeforeItMerges()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = await ConnectAsync(source);
		await harness.AddScriptedChallengerAsync("Challenger", ["--outcome", "challenged", "--note", Finding, "--report", FindingReport, "--proof", Proof], ["--outcome", "held"]);
		Agent reviewer = await AddReviewerAsync(harness, ["--outcome", "approved", "--note", ReviewNote, "--report", ReviewNote], ["--outcome", "upheld", "--note", "reproduced it"], ["--outcome", "approved"]);
		WorkCard card = await harness.AddCardAsync("Card", await AddWorkerAsync(harness), reviewer);

		IReadOnlyList<CardRound> rounds = await RunToCompleteAsync(harness, card);

		Assert.Equal("Work:Completed,Gate:Skipped,Review:Approved,Challenge:Challenged,ProofCheck:Upheld,Work:Completed,Gate:Skipped,Review:Approved,Challenge:Held,Merge:Merged", RoundHistory.Describe(rounds));
		Assert.Equal([1, 1, 1, 1, 1, 2, 2, 2, 2, 2], rounds.Select(round => round.Attempt));
		foreach (string expected in new[] { Finding, FindingReport, Proof, "reproduced it" })
		{
			Assert.Contains(expected, rounds[5].Briefing, StringComparison.Ordinal);
		}

		Assert.Contains(FindingReport, rounds[7].Briefing, StringComparison.Ordinal);
		Assert.All(rounds.Where(round => round.Kind == RoundKind.Challenge), round => Assert.DoesNotContain(ReviewNote, round.Briefing, StringComparison.Ordinal));
		Assert.DoesNotContain("reproduced it", rounds[8].Briefing, StringComparison.Ordinal);

		// Shutting the orchestrator down waits for the merged card's workspace to be removed, so git is quiet when the hub is read.
		await harness.StopOrchestratorAsync();
		Assert.Equal("second", await harness.Clone.ReadFileAtAsync("main", "feature.txt"));
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task AProvenFindingOnACardWithoutAReviewer_GoesStraightToTheWorker()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = await ConnectAsync(source);
		await harness.AddScriptedChallengerAsync("Challenger", ["--outcome", "challenged", "--note", Finding, "--report", FindingReport, "--proof", Proof], ["--outcome", "held"]);
		WorkCard card = await harness.AddCardAsync("Card", await AddWorkerAsync(harness));

		IReadOnlyList<CardRound> rounds = await RunToCompleteAsync(harness, card);

		Assert.Equal("Work:Completed,Gate:Skipped,Review:Skipped,Challenge:Challenged,Work:Completed,Gate:Skipped,Review:Skipped,Challenge:Held,Merge:Merged", RoundHistory.Describe(rounds));
		Assert.Equal([1, 1, 1, 1, 2, 2, 2, 2, 2], rounds.Select(round => round.Attempt));
		Assert.Contains(FindingReport, rounds[4].Briefing, StringComparison.Ordinal);
		Assert.Contains(Proof, rounds[4].Briefing, StringComparison.Ordinal);

		// Shutting the orchestrator down waits for the merged card's workspace to be removed, so git is quiet when the hub is read.
		await harness.StopOrchestratorAsync();
		Assert.Equal("second", await harness.Clone.ReadFileAtAsync("main", "feature.txt"));
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task OutcomesReportedWithoutANote_AreRecordedWithADefaultOneAndNeverStopTheCard()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = await ConnectAsync(source);
		await harness.AddScriptedChallengerAsync("Challenger", ["--outcome", "challenged", "--proof", Proof], ["--outcome", "challenged", "--proof", Proof], ["--outcome", "declined"]);
		Agent reviewer = await AddReviewerAsync(harness, ["--outcome", "approved"], ["--outcome", "upheld"], ["--outcome", "approved"], ["--outcome", "dismissed"]);
		WorkCard first = await harness.AddCardAsync("First", await AddWorkerAsync(harness), reviewer);
		WorkCard second = await harness.AddCardAsync("Second", await harness.AddWorkerAsync("Other worker", "--write", "other.txt=other"));

		IReadOnlyList<CardRound> rounds = await RunToCompleteAsync(harness, first);
		await harness.WaitForLaneAsync(second.Id, CardLane.Complete, RuntimeTestTimeouts.Wait);
		IReadOnlyList<CardRound> declined = await harness.GetHistoryAsync(second.Id);

		Assert.Equal("Work:Completed,Gate:Skipped,Review:Approved,Challenge:Challenged,ProofCheck:Upheld,Work:Completed,Gate:Skipped,Review:Approved,Challenge:Challenged,ProofCheck:Dismissed,Merge:Merged", RoundHistory.Describe(rounds));
		Assert.All(rounds.Where(round => round.Kind is RoundKind.Challenge or RoundKind.ProofCheck), round => Assert.EndsWith("without saying " + (round.Kind == RoundKind.Challenge ? "what it is." : "why."), round.Note, StringComparison.Ordinal));
		Assert.Equal("Work:Completed,Gate:Skipped,Review:Skipped,Challenge:Declined,Merge:Merged", RoundHistory.Describe(declined));
		Assert.Equal("The challenger declined without saying why.", declined[3].Note);
	}

	private static async Task<RuntimeHarness> ConnectAsync(TempGitRepository source)
	{
		RuntimeHarness harness = new(roundTimeoutMinutes: 1);
		await harness.ConnectRepositoryAsync(source);

		return harness;
	}

	// Writes the feature differently on its second run, so a merged fix can be told from the first try.
	private static async Task<Agent> AddWorkerAsync(RuntimeHarness harness)
	{
		string script = await harness.WriteScriptAsync(["--write", "feature.txt=first"], ["--write", "feature.txt=second"]);

		return await harness.AddAgentAsync(FakeHarnessAgent.ScriptInput("Worker", HarnessKind.Other, canWork: true, canReview: false, script));
	}

	// One agent runs the card's review and proof check rounds, so its runs are listed in the order the card reaches them.
	private static async Task<Agent> AddReviewerAsync(RuntimeHarness harness, params string[][] runs)
	{
		return await harness.AddAgentAsync(FakeHarnessAgent.ScriptInput("Reviewer", HarnessKind.Other, canWork: false, canReview: true, await harness.WriteScriptAsync(runs)));
	}

	private static async Task<IReadOnlyList<CardRound>> RunToCompleteAsync(RuntimeHarness harness, WorkCard card)
	{
		await harness.StartPipelineAsync();
		await harness.WaitForLaneAsync(card.Id, CardLane.Complete, RuntimeTestTimeouts.Wait);

		return await harness.GetHistoryAsync(card.Id);
	}
}
