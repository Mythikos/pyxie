using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services;
using Pyxie.Data.Services.ReadModels;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Services;

/// <summary>Every place that counts how often a card was sent back counts a challenger's finding once, and only when it sent the card back.</summary>
public sealed class CardServiceFindingSendBackTests
{
	[Theory]
	[InlineData("Challenge:Challenged", 1)]
	[InlineData("Challenge:Challenged Work:Open", 1)]
	[InlineData("Challenge:Challenged ProofCheck:Open", 0)]
	[InlineData("Challenge:Challenged ProofCheck:Blocked", 0)]
	[InlineData("Challenge:Challenged ProofCheck:Errored", 0)]
	[InlineData("Challenge:Challenged ProofCheck:Interrupted ProofCheck:Open", 0)]
	[InlineData("Challenge:Challenged ProofCheck:Dismissed Merge:Merged", 0)]
	[InlineData("Challenge:Challenged ProofCheck:Upheld", 1)]
	[InlineData("Challenge:Challenged ProofCheck:Errored ProofCheck:Upheld Work:Completed", 1)]
	[InlineData("Challenge:Challenged ProofCheck:Blocked Work:Open", 1)]
	[InlineData("Challenge:Challenged ProofCheck:Blocked Work:Completed", 1)]
	[InlineData("Challenge:Challenged ProofCheck:Blocked Work:Completed Challenge:Challenged ProofCheck:Dismissed Merge:Merged", 1)]
	[InlineData("Challenge:Challenged ProofCheck:Blocked Work:Completed Challenge:Challenged ProofCheck:Upheld Work:Open", 2)]
	public async Task EveryRead_CountsAFindingAsASendBackOnlyWhenItSentTheCardBack(string history, int expected)
	{
		CancellationToken token = TestContext.Current.CancellationToken;
		await using TestDatabase database = new();
		WorkCard other = await TestData.AddCardAsync(database, "Other", CardLane.Challenge);
		await TestData.AddRoundAsync(database, other.Id, 1, RoundKind.Challenge, RoundOutcome.Challenged, "Chuck", note: "Another card's finding");
		WorkCard card = await TestData.AddCardAsync(database, "Challenged", CardLane.Challenge);
		await TestData.AddRoundAsync(database, card.Id, 1, RoundKind.Work, RoundOutcome.Completed, "Wanda");
		int sequence = 2;
		foreach ((RoundKind kind, RoundOutcome? outcome) in RoundSteps.Parse(history))
		{
			await TestData.AddRoundAsync(database, card.Id, sequence++, kind, outcome, note: "Note");
		}

		CardService service = new(database.ContextFactory, database.Clock);

		CardHistorySummary whole = (await service.GetBoardAsync(token)).Single(entry => entry.Card.Id == card.Id).History;
		CardHistorySummary paged = (await service.GetBoardPageAsync(0, 10, token)).Single(entry => entry.Card.Id == card.Id).History;
		CardHistorySummary fromHistory = CardHistorySummary.From(card.State, ResultAssert.Succeeded(await service.GetHistoryAsync(card.Id, token)).Select(RoundSummary.From));

		Assert.Equal((expected, expected, expected), (whole.SendBacks, paged.SendBacks, fromHistory.SendBacks));
		Assert.Equal(whole, paged);
		Assert.Equal(whole, fromHistory);
	}
}
