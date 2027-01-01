using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Instructions;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Runtime.Orchestration;
using Pyxie.Tests.Runtime.Orchestration;
using Pyxie.Tests.Runtime.Processes;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Harnesses;

public sealed class ProjectInstructionDeliveryTests
{
	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task SaveBetweenClaimAndLaunchChangesOnlyTheNextRoundsDeliveredInstructions()
	{
		CancellationToken token = TestContext.Current.CancellationToken;
		await using PipelineRig pipeline = new();
		await using HarnessRig harness = await HarnessRig.CreateAsync();
		string workRecord = harness.Combine("work.jsonl");
		string reviewRecord = harness.Combine("review.jsonl");
		Agent worker = ResultAssert.Succeeded(await pipeline.Agents.CreateAsync(FakeHarnessAgent.Input("Builder", HarnessKind.Other, true, false, "--record", workRecord), token));
		Agent reviewer = ResultAssert.Succeeded(await pipeline.Agents.CreateAsync(FakeHarnessAgent.Input("Inspector", HarnessKind.Other, false, true, "--record", reviewRecord, "--outcome", "approved"), token));
		string challengeRecord = harness.Combine("challenge.jsonl");
		ResultAssert.Succeeded(await pipeline.Agents.CreateAsync(FakeHarnessAgent.Input("Skeptic", HarnessKind.Other, false, false, "--record", challengeRecord, "--outcome", "held") with { CanChallenge = true }, token));
		WorkCard card = await pipeline.CreateCardAsync("Widget", worker.Id, reviewer.Id, "Print {CARD_NAME} literally.");
		InstructionSettingsService settings = new(pipeline.Database.ContextFactory);
		InstructionTemplates first = new("Implement {CARD_DESCRIPTION}", "Earlier criteria.", "Earlier attack.");
		InstructionSettings saved = ResultAssert.Succeeded(await settings.SaveAsync(first, 0, token));
		PipelineWork work = await pipeline.ClaimAsync();
		InstructionTemplates second = new("New worker policy.", "Check {CARD_NAME} and its tests.", "Attack {CARD_NAME}.");
		ResultAssert.Succeeded(await settings.SaveAsync(second, saved.Version, token));

		RoundVerdict worked = await harness.StartAsync(work, RuntimeTestTimeouts.Wait, token);
		Assert.Equal(RoundResult.Succeeded, worked.Result);
		string workFile = await File.ReadAllTextAsync(harness.BriefingFile, token);
		Assert.Equal("Implement Print {CARD_NAME} literally.", workFile);
		string workInput = (await FakeHarnessRecord.ReadSingleAsync(workRecord)).Input;
		Assert.Equal(PipelineContract.Prompt, workInput);

		PipelineWork review = Assert.IsType<PipelineWork>(await pipeline.RecordAsync(work, worked.Result, worked.Note, worked.Report));
		Assert.Equal(RoundKind.Review, review.Kind);
		RoundVerdict reviewed = await harness.StartAsync(review, RuntimeTestTimeouts.Wait, token);
		Assert.Equal(RoundResult.Succeeded, reviewed.Result);
		string reviewFile = await File.ReadAllTextAsync(harness.BriefingFile, token);
		Assert.Equal("Check Widget and its tests.", reviewFile);
		string reviewInput = (await FakeHarnessRecord.ReadSingleAsync(reviewRecord)).Input;
		Assert.Equal(PipelineContract.Prompt, reviewInput);

		PipelineWork challenge = Assert.IsType<PipelineWork>(await pipeline.RecordAsync(review, reviewed.Result, reviewed.Note, reviewed.Report));
		Assert.Equal(RoundKind.Challenge, challenge.Kind);
		RoundVerdict challenged = await harness.StartAsync(challenge, RuntimeTestTimeouts.Wait, token);
		Assert.Equal(RoundResult.Succeeded, challenged.Result);
		string challengeFile = await File.ReadAllTextAsync(harness.BriefingFile, token);
		Assert.Equal("Attack Widget.", challengeFile);
		string challengeInput = (await FakeHarnessRecord.ReadSingleAsync(challengeRecord)).Input;
		Assert.Equal(PipelineContract.Prompt, challengeInput);

		IReadOnlyList<CardRound> history = ResultAssert.Succeeded(await pipeline.Cards.GetHistoryAsync(card.Id, token));
		CardRound recordedWork = Assert.Single(history, round => round.Kind == RoundKind.Work);
		CardRound recordedReview = Assert.Single(history, round => round.Kind == RoundKind.Review);
		Assert.Equal(workFile, recordedWork.Briefing);
		Assert.Equal(workInput, recordedWork.LaunchMessage);
		Assert.Equal(reviewFile, recordedReview.Briefing);
		Assert.Equal(reviewInput, recordedReview.LaunchMessage);
		CardRound recordedChallenge = Assert.Single(history, round => round.Kind == RoundKind.Challenge);
		Assert.Equal(challengeFile, recordedChallenge.Briefing);
		Assert.Equal(challengeInput, recordedChallenge.LaunchMessage);
	}
}
