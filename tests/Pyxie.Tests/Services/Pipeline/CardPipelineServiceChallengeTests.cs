using Microsoft.EntityFrameworkCore;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Limits;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Services.Pipeline;

/// <summary>A challenged card goes through the challenge after its review, a proven finding is judged by the card's reviewer, and every way it can end is recorded on the card.</summary>
public sealed class CardPipelineServiceChallengeTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	private static async Task<(PipelineRig Rig, WorkCard Card)> ArrangeAsync(CardChallenge? challenge = null, bool hasReviewer = true, int attemptLimit = 5)
	{
		PipelineRig rig = await PipelineArrangement.CreateRigWithGateAsync();
		await rig.AddChallengerAsync();
		Agent reviewer = await TestData.AddAgentAsync(rig.Database, "Rita", canWork: false, canReview: true);
		WorkCard card = await rig.CreateCardAsync("Card", reviewerAgentId: hasReviewer ? reviewer.Id : null, attemptLimit: attemptLimit, challenge: challenge);

		return (rig, card);
	}

	private static async Task<PipelineWork> RecordNextAsync(PipelineRig rig, PipelineWork work, RoundResult result, string? note = null, string? report = null, string? proof = null)
	{
		PipelineWork? next = await rig.RecordAsync(work, result, note, report, proof);
		Assert.NotNull(next);

		return next;
	}

	private static async Task<string[]> LastAsync(PipelineRig rig, WorkCard card, int count)
	{
		return [.. (await PipelineRoundLog.ReadAsync(rig.Database, card.Id)).TakeLast(count)];
	}

	[Fact]
	public async Task RecordResultAsync_OfAnApprovedReview_OpensTheChallengeInItsLaneWithTheChallenger()
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync();
		await using (rig)
		{
			PipelineWork challenge = await rig.SucceedAsync(await rig.ClaimAtAsync(RoundKind.Review));

			Assert.Equal((RoundKind.Challenge, 1), (challenge.Kind, challenge.Attempt));
			Assert.Equal(PipelineRig.ChallengerName, challenge.Agent?.Name);
			Assert.True(challenge.MayDecline, "The card leaves the challenge to the challenger's choice.");
			Assert.Equal(PipelineContract.Prompt, challenge.LaunchMessage);
			Assert.Contains("## Your job", challenge.Briefing, StringComparison.Ordinal);
			Assert.Equal(CardLane.Challenge, (await TestData.FindCardAsync(rig.Database, card.Id))?.Lane);
		}
	}

	[Theory]
	[InlineData(RoundResult.Succeeded, null, RoundOutcome.Held)]
	[InlineData(RoundResult.Declined, "Only a comment changed.", RoundOutcome.Declined)]
	[InlineData(RoundResult.Unproven, "It may fail under load.", RoundOutcome.Unproven)]
	public async Task RecordResultAsync_OfAChallengeThatProvedNothing_RecordsItAndOpensTheMerge(RoundResult result, string? note, RoundOutcome outcome)
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync();
		await using (rig)
		{
			PipelineWork merge = await RecordNextAsync(rig, await rig.ClaimAtAsync(RoundKind.Challenge), result, note);

			Assert.Equal((RoundKind.Merge, 1), (merge.Kind, merge.Attempt));
			Assert.Equal([$"Challenge@1:{outcome}", "Merge@1:Open"], await LastAsync(rig, card, 2));
			Assert.Equal(note, (await TestData.ReadRoundsAsync(rig.Database, card.Id))[^2].Note);
		}
	}

	[Fact]
	public async Task RecordResultAsync_OfAProvenFinding_AsksTheReviewerWithoutUsingAnAttemptAndADismissalMerges()
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync(attemptLimit: 1);
		await using (rig)
		{
			PipelineWork check = await RecordNextAsync(rig, await rig.ClaimAtAsync(RoundKind.Challenge), RoundResult.Failed, "FINDING", "REPORT", "PROOF");

			Assert.Equal((RoundKind.ProofCheck, 1), (check.Kind, check.Attempt));
			Assert.Equal("Rita", check.Agent?.Name);
			Assert.False(check.MayDecline, "Only a challenge can be declined.");
			string finding = BriefingSections.Get(check.Briefing!, "The finding");
			Assert.Contains("FINDING", finding, StringComparison.Ordinal);
			Assert.Contains("PROOF", check.Briefing, StringComparison.Ordinal);
			Assert.Equal(CardLane.Challenge, (await TestData.FindCardAsync(rig.Database, card.Id))?.Lane);

			PipelineWork merge = await RecordNextAsync(rig, check, RoundResult.Succeeded, "The task asks for this.");

			Assert.Equal(RoundKind.Merge, merge.Kind);
			Assert.Equal(["Challenge@1:Challenged", "ProofCheck@1:Dismissed", "Merge@1:Open"], await LastAsync(rig, card, 3));
		}
	}

	[Theory]
	[InlineData(CardChallenge.ChallengersChoice, null)]
	[InlineData(CardChallenge.Always, " \n")]
	public async Task RecordResultAsync_OfAFindingWithoutAProof_RecordsItAsUnprovenAndOpensTheMerge(CardChallenge challenge, string? proof)
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync(challenge);
		await using (rig)
		{
			await RecordNextAsync(rig, await rig.ClaimAtAsync(RoundKind.Challenge), RoundResult.Failed, "FINDING", "REPORT", proof);

			Assert.Equal(["Challenge@1:Unproven", "Merge@1:Open"], await LastAsync(rig, card, 2));
			CardRound recorded = (await TestData.ReadRoundsAsync(rig.Database, card.Id))[^2];
			Assert.Equal(("FINDING", "REPORT", null), (recorded.Note, recorded.Report, recorded.Proof));
		}
	}

	[Fact]
	public async Task RecordResultAsync_OfAProvenFinding_StoresTheReportAndTheProofApart()
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync();
		await using (rig)
		{
			string longest = new('p', PyxieLimits.MaxRoundProofLength);
			PipelineWork challenge = await rig.ClaimAtAsync(RoundKind.Challenge);
			Assert.Contains("Proof", ResultAssert.Failed(await rig.Pipeline.RecordResultAsync(challenge.RoundId, RoundResult.Failed, new RoundReport("FINDING", "REPORT") { Proof = longest + "p" }, Token)), StringComparison.Ordinal);

			await RecordNextAsync(rig, challenge, RoundResult.Failed, "FINDING", "REPORT", longest);

			CardRound recorded = (await TestData.ReadRoundsAsync(rig.Database, card.Id))[^2];
			Assert.Equal(("REPORT", longest), (recorded.Report, recorded.Proof));
		}
	}

	[Theory]
	[InlineData(RoundKind.Work, RoundResult.Succeeded)]
	[InlineData(RoundKind.Review, RoundResult.Failed)]
	[InlineData(RoundKind.Challenge, RoundResult.Succeeded)]
	[InlineData(RoundKind.Challenge, RoundResult.Unproven)]
	[InlineData(RoundKind.Challenge, RoundResult.Errored)]
	[InlineData(RoundKind.Challenge, RoundResult.Blocked)]
	[InlineData(RoundKind.ProofCheck, RoundResult.Failed)]
	[InlineData(RoundKind.Merge, RoundResult.Failed)]
	public async Task RecordResultAsync_OfAProofWithAnythingButAFinding_IsRefusedAndTheRoundStaysOpen(RoundKind kind, RoundResult result)
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync();
		await using (rig)
		{
			PipelineWork running = kind == RoundKind.ProofCheck
				? await RecordNextAsync(rig, await rig.ClaimAtAsync(RoundKind.Challenge), RoundResult.Failed, "FINDING", proof: "PROOF")
				: await rig.ClaimAtAsync(kind);
			RoundReport report = new("Note", "Report") { Proof = "PROOF" };

			Assert.Equal("Only a challenge round that reports a finding can have a proof.", ResultAssert.Failed(await rig.Pipeline.RecordResultAsync(running.RoundId, result, report, Token)));
			Assert.Equal("Only a challenge round that reports a finding can have a proof.", ResultAssert.Failed(await rig.Pipeline.InterruptAsync(running.RoundId, report, Token)));
			Assert.Equal([$"{kind}@1:Open"], await LastAsync(rig, card, 1));
		}
	}

	[Fact]
	public async Task RecordResultAsync_OfAnUpheldFinding_SendsTheCardToTheWorkerWithTheFindingTheProofAndTheRulingAndChallengesTheFix()
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync();
		await using (rig)
		{
			PipelineWork check = await RecordNextAsync(rig, await rig.ClaimAtAsync(RoundKind.Challenge), RoundResult.Failed, "FINDING", "REPORT", "PROOF");
			PipelineWork work = await RecordNextAsync(rig, check, RoundResult.Failed, "RULING", "RULINGREPORT");

			Assert.Equal((RoundKind.Work, 2), (work.Kind, work.Attempt));
			Assert.All(["FINDING", "PROOF", "RULING", "RULINGREPORT"], text => Assert.Contains(text, work.Briefing, StringComparison.Ordinal));

			PipelineWork review = await rig.AdvanceToAsync(work, RoundKind.Review);
			Assert.All(["FINDING", "PROOF", "RULINGREPORT"], text => Assert.Contains(text, review.Briefing, StringComparison.Ordinal));
			PipelineWork again = await rig.SucceedAsync(review);
			Assert.Equal((RoundKind.Challenge, 2), (again.Kind, again.Attempt));
			Assert.Equal(["Challenge@1:Challenged", "ProofCheck@1:Upheld", "Work@2:Completed", "Gate@2:Passed", "Review@2:Approved", "Challenge@2:Open"], await LastAsync(rig, card, 6));
		}
	}

	[Fact]
	public async Task RecordResultAsync_OfAProvenFindingWithoutAReviewer_SendsTheCardToTheWorkerAndStopsItAtWorkOnTheLastAttempt()
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync(hasReviewer: false, attemptLimit: 2);
		await using (rig)
		{
			PipelineWork work = await RecordNextAsync(rig, await rig.ClaimAtAsync(RoundKind.Challenge), RoundResult.Failed, "FINDING", proof: "PROOF");
			Assert.Equal((RoundKind.Work, 2), (work.Kind, work.Attempt));
			string reason = BriefingSections.GetUntil(work.Briefing!, "Why this card came back", "History");
			Assert.Contains("FINDING", reason, StringComparison.Ordinal);
			Assert.Contains("PROOF", reason, StringComparison.Ordinal);

			Assert.Null(await rig.RecordAsync(await rig.AdvanceToAsync(work, RoundKind.Challenge), RoundResult.Failed, "STILL BROKEN", proof: "PROOF"));

			WorkCard? stopped = await TestData.FindCardAsync(rig.Database, card.Id);
			Assert.Equal((CardLane.Queue, CardState.Error), (stopped?.Lane, stopped?.State));
			Assert.Null(stopped?.ResumeRound);
			Assert.Equal("Stopped after 2 attempts. Challenge Challenged: STILL BROKEN", Assert.Single(await rig.Cards.GetBoardAsync(Token)).History.StopReason);
		}
	}

	[Theory]
	[InlineData(RoundKind.Challenge)]
	[InlineData(RoundKind.ProofCheck)]
	public async Task RecordResultAsync_OfAnErrorOrABlock_StaysAtThatStage(RoundKind kind)
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync();
		await using (rig)
		{
			PipelineWork running = await rig.ClaimAtAsync(RoundKind.Challenge);
			if (kind == RoundKind.ProofCheck)
			{
				running = await RecordNextAsync(rig, running, RoundResult.Failed, "FINDING", proof: "PROOF");
			}

			PipelineWork again = await RecordNextAsync(rig, running, RoundResult.Errored, "It crashed.");
			Assert.Equal((kind, 2), (again.Kind, again.Attempt));
			Assert.Contains("It crashed.", BriefingSections.Get(again.Briefing!, "How the previous attempt ended"), StringComparison.Ordinal);

			Assert.Null(await rig.RecordAsync(again, RoundResult.Blocked, "A person is needed."));
			ResultAssert.Succeeded(await rig.Cards.RetryAsync(card.Id, Token));
			PipelineWork resumed = await rig.ClaimAsync();
			Assert.Equal((kind, 1), (resumed.Kind, resumed.Attempt));
		}
	}

	[Theory]
	[InlineData(RoundKind.Challenge)]
	[InlineData(RoundKind.ProofCheck)]
	public async Task ClaimNextAsync_AfterAnInterruption_ResumesTheSameStageOnTheSameAttempt(RoundKind kind)
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync();
		await using (rig)
		{
			PipelineWork running = await rig.ClaimAtAsync(RoundKind.Challenge);
			if (kind == RoundKind.ProofCheck)
			{
				running = await RecordNextAsync(rig, running, RoundResult.Failed, "FINDING", proof: "PROOF");
			}

			ResultAssert.Succeeded(await rig.Pipeline.InterruptAsync(running.RoundId, "Stopped.", Token));
			PipelineWork resumed = await rig.ClaimAsync();

			Assert.Equal((card.Id, kind, 1), (resumed.CardId, resumed.Kind, resumed.Attempt));
		}
	}

	[Fact]
	public async Task RecordResultAsync_OfAnOutdatedMerge_DoesNotChallengeTheSameWorkTwiceButAResolutionIsChallenged()
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync();
		await using (rig)
		{
			await rig.AddMergerAsync();
			PipelineWork gate = await RecordNextAsync(rig, await rig.ClaimAtAsync(RoundKind.Merge), RoundResult.Outdated);
			PipelineWork merge = await rig.SucceedAsync(gate);
			Assert.Equal(RoundKind.Merge, merge.Kind);

			PipelineWork resolve = await rig.ConflictAsync(merge);
			PipelineWork review = await rig.AdvanceToAsync(resolve, RoundKind.Review);
			PipelineWork challenge = await rig.SucceedAsync(review);

			Assert.Equal(RoundKind.Challenge, challenge.Kind);
			Assert.Contains("## The resolution", challenge.Briefing, StringComparison.Ordinal);
			Assert.Equal(["Challenge@1:Held", "Merge@1:Outdated", "Gate@1:Passed", "Merge@1:Conflicted", "Resolve@2:Resolved", "Gate@2:Passed", "Review@2:Approved", "Challenge@2:Open"], await LastAsync(rig, card, 8));
		}
	}

	[Fact]
	public async Task RecordResultAsync_OfADeclineOnACardThatIsAlwaysChallenged_IsRefusedAndTheRoundStaysOpen()
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync(CardChallenge.Always);
		await using (rig)
		{
			PipelineWork challenge = await rig.ClaimAtAsync(RoundKind.Challenge);

			Assert.False(challenge.MayDecline, "The card is always challenged.");
			Assert.Contains("you cannot decline it", challenge.Briefing, StringComparison.Ordinal);
			Assert.DoesNotContain("- `declined`", challenge.Briefing, StringComparison.Ordinal);
			Assert.Equal("This card is always challenged.", ResultAssert.Failed(await rig.Pipeline.RecordResultAsync(challenge.RoundId, RoundResult.Declined, new RoundReport("Trivial.", null), Token)));
			Assert.Equal(["Challenge@1:Open"], await LastAsync(rig, card, 1));
			await RecordNextAsync(rig, challenge, RoundResult.Errored, PipelineWork.CannotDeclineNote);
		}
	}

	[Theory]
	[InlineData(RoundResult.Failed)]
	[InlineData(RoundResult.Declined)]
	[InlineData(RoundResult.Unproven)]
	public async Task RecordResultAsync_OfAChallengeWithoutTheNoteItNeeds_IsRefused(RoundResult result)
	{
		(PipelineRig rig, WorkCard _) = await ArrangeAsync();
		await using (rig)
		{
			PipelineWork challenge = await rig.ClaimAtAsync(RoundKind.Challenge);

			Assert.Contains("A note is required", ResultAssert.Failed(await rig.Pipeline.RecordResultAsync(challenge.RoundId, result, new RoundReport(" ", null), Token)), StringComparison.Ordinal);
		}
	}

	[Fact]
	public async Task RetryAsync_OfACardStoppedAtItsChallengeAndSetToNever_GoesStraightToTheMerge()
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync();
		await using (rig)
		{
			Assert.Null(await rig.RecordAsync(await rig.ClaimAtAsync(RoundKind.Challenge), RoundResult.Blocked, "No access."));
			ResultAssert.Succeeded(await rig.Cards.UpdateAsync(card.Id, new CardInput(card.Name, card.Description, card.CategoryId, card.WorkerAgentId, card.ReviewerAgentId, card.AttemptLimit) { Challenge = CardChallenge.Never }, Token));
			ResultAssert.Succeeded(await rig.Cards.RetryAsync(card.Id, Token));

			PipelineWork merge = await rig.ClaimAsync();

			Assert.Equal(RoundKind.Merge, merge.Kind);
			Assert.Equal(["Challenge@1:Blocked", "Challenge@1:Skipped", "Merge@1:Open"], await LastAsync(rig, card, 3));
		}
	}

	[Fact]
	public async Task RetryAsync_OfACardStoppedAtItsMergeAndSetToAlways_IsChallengedBeforeItMerges()
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync(CardChallenge.Never);
		await using (rig)
		{
			Assert.Null(await rig.RecordAsync(await rig.ClaimAtAsync(RoundKind.Merge), RoundResult.Blocked, "The hub is gone."));
			ResultAssert.Succeeded(await rig.Cards.UpdateAsync(card.Id, new CardInput(card.Name, card.Description, card.CategoryId, card.WorkerAgentId, card.ReviewerAgentId, card.AttemptLimit) { Challenge = CardChallenge.Always }, Token));
			ResultAssert.Succeeded(await rig.Cards.RetryAsync(card.Id, Token));

			PipelineWork challenge = await rig.ClaimAsync();

			Assert.Equal(RoundKind.Challenge, challenge.Kind);
			Assert.Equal(RoundKind.Merge, (await rig.SucceedAsync(challenge)).Kind);
		}
	}

	[Fact]
	public async Task RecordResultAsync_WhenTheChallengerIsRemovedDuringTheReview_SkipsTheChallenge()
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync();
		await using (rig)
		{
			PipelineWork review = await rig.ClaimAtAsync(RoundKind.Review);
			await rig.Agents.ReplaceChallengerAsync(null);

			PipelineWork merge = await rig.SucceedAsync(review);

			Assert.Equal(RoundKind.Merge, merge.Kind);
			Assert.Equal("This card is not challenged.", (await TestData.ReadRoundsAsync(rig.Database, card.Id))[^2].Note);
		}
	}

	[Fact]
	public async Task RecordResultAsync_WhenACardThatMustBeChallengedHasNoChallenger_BlocksItInsteadOfMerging()
	{
		(PipelineRig rig, WorkCard card) = await ArrangeAsync(CardChallenge.Always);
		await using (rig)
		{
			PipelineWork review = await rig.ClaimAtAsync(RoundKind.Review);
			await using (ProjectDbContext context = rig.Database.CreateContext())
			{
				await context.Agents.ExecuteUpdateAsync(changes => changes.SetProperty(agent => agent.CanChallenge, false), Token);
			}

			Assert.Null(await rig.RecordAsync(review, RoundResult.Succeeded));

			WorkCard? stopped = await TestData.FindCardAsync(rig.Database, card.Id);
			Assert.Equal((CardLane.Queue, CardState.Error, RoundKind.Challenge), (stopped?.Lane, stopped?.State, stopped?.ResumeRound));
			CardRound blocked = (await TestData.ReadRoundsAsync(rig.Database, card.Id))[^1];
			Assert.Equal((RoundOutcome.Blocked, "This card is always challenged, but no challenger is chosen."), (blocked.Outcome, blocked.Note));
		}
	}

	[Fact]
	public async Task ClaimNextAsync_ResumesACardInChallengeBeforeOneInReview_AndGivesTheBoardThatOrderToo()
	{
		(PipelineRig rig, WorkCard first) = await ArrangeAsync();
		await using (rig)
		{
			WorkCard second = await rig.CreateCardAsync("Second", reviewerAgentId: first.ReviewerAgentId);
			PipelineWork challenge = await rig.ClaimAtAsync(RoundKind.Challenge);
			PipelineWork review = await rig.AdvanceToAsync(await rig.ClaimAsync(), RoundKind.Review);
			ResultAssert.Succeeded(await rig.Pipeline.InterruptAsync(review.RoundId, "Stopped.", Token));
			ResultAssert.Succeeded(await rig.Pipeline.InterruptAsync(challenge.RoundId, "Stopped.", Token));
			await TestData.AddCardAsync(rig.Database, "Done", CardLane.Complete);

			Assert.Equal(["Second", "Card", "Done"], (await rig.Cards.GetBoardAsync(Token)).Select(card => card.Card.Name));
			Assert.Equal(first.Id, (await rig.ClaimAsync()).CardId);
			Assert.Equal(second.Id, (await rig.ClaimAsync()).CardId);
		}
	}
}
