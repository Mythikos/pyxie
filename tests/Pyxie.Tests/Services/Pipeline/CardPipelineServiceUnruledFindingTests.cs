using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Data.Services.ReadModels;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Services.Pipeline;

/// <summary>A person can take the reviewer off a card whose proof check stopped. The finding, which nobody ruled on, then goes to the worker and counts as what sent the card back.</summary>
public sealed class CardPipelineServiceUnruledFindingTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	private static async Task<(int Board, int Page, int History)> SendBacksAsync(PipelineRig rig, WorkCard card)
	{
		return (
			Assert.Single(await rig.Cards.GetBoardAsync(Token)).History.SendBacks,
			Assert.Single(await rig.Cards.GetBoardPageAsync(0, 10, Token)).History.SendBacks,
			CardHistorySummary.From(card.State, ResultAssert.Succeeded(await rig.Cards.GetHistoryAsync(card.Id, Token)).Select(RoundSummary.From)).SendBacks);
	}

	[Fact]
	public async Task RetryAsync_AfterTheReviewerOfABlockedProofCheckIsRemoved_GivesTheFindingToTheWorkerAndCountsItAsASendBack()
	{
		await using PipelineRig rig = await PipelineArrangement.CreateRigWithGateAsync();
		await rig.AddChallengerAsync();
		Agent reviewer = await TestData.AddAgentAsync(rig.Database, "Rita", canWork: false, canReview: true);
		WorkCard card = await rig.CreateCardAsync("Card", reviewerAgentId: reviewer.Id);
		PipelineWork? check = await rig.RecordAsync(await rig.ClaimAtAsync(RoundKind.Challenge), RoundResult.Failed, "FINDING", "REPORT", "PROOF");
		Assert.NotNull(check);
		Assert.Equal(RoundKind.ProofCheck, check.Kind);
		Assert.Equal((0, 0, 0), await SendBacksAsync(rig, card));
		Assert.Null(await rig.RecordAsync(check, RoundResult.Blocked, "SECRETBLOCK"));
		Assert.Equal((0, 0, 0), await SendBacksAsync(rig, card));

		ResultAssert.Succeeded(await rig.Cards.UpdateAsync(card.Id, new CardInput(card.Name, card.Description, card.CategoryId, card.WorkerAgentId, null, card.AttemptLimit) { Challenge = card.Challenge }, Token));
		ResultAssert.Succeeded(await rig.Cards.RetryAsync(card.Id, Token));
		PipelineWork work = await rig.ClaimAsync();

		Assert.Equal((RoundKind.Work, 1), (work.Kind, work.Attempt));
		string reason = BriefingSections.GetUntil(work.Briefing!, "Why this card came back", "History");
		Assert.All(["FINDING", "REPORT", "PROOF"], text => Assert.Contains(text, reason, StringComparison.Ordinal));
		Assert.Equal((1, 1, 1), await SendBacksAsync(rig, card));

		PipelineWork again = await rig.AdvanceToAsync(work, RoundKind.Challenge);

		string earlier = BriefingSections.GetUntil(again.Briefing!, "Earlier challenges", "History");
		Assert.Contains("Sent to the worker: Round ", earlier, StringComparison.Ordinal);
		Assert.Contains("FINDING", earlier, StringComparison.Ordinal);
		Assert.DoesNotContain("SECRET", again.Briefing, StringComparison.Ordinal);
		Assert.Equal((1, 1, 1), await SendBacksAsync(rig, card));
	}
}
