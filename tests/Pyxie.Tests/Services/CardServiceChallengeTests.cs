using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Services;

/// <summary>Whether a card is challenged is decided when it is created and kept: a card whose creator did not say leaves it to the challenger when the project has one, and is never challenged otherwise.</summary>
public sealed class CardServiceChallengeTests
{
	private const string NoChallengerMessage = "The project has no challenger, so this card cannot be challenged.";

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	private static Task<Agent> AddChallengerAsync(TestDatabase database)
	{
		return TestData.AddAgentAsync(database, "Chuck", canWork: false, canReview: false, canChallenge: true);
	}

	private static async Task<CardInput> InputAsync(TestDatabase database, CardChallenge? challenge)
	{
		return await TestCardInput.CreateAsync(database, "Card") with { Challenge = challenge };
	}

	[Theory]
	[InlineData(false, null, CardChallenge.Never)]
	[InlineData(true, null, CardChallenge.ChallengersChoice)]
	[InlineData(true, CardChallenge.Never, CardChallenge.Never)]
	[InlineData(true, CardChallenge.ChallengersChoice, CardChallenge.ChallengersChoice)]
	[InlineData(true, CardChallenge.Always, CardChallenge.Always)]
	public async Task CreateAsync_StoresTheSettingOrTheDefault(bool hasChallenger, CardChallenge? challenge, CardChallenge expected)
	{
		await using TestDatabase database = new();
		if (hasChallenger)
		{
			await AddChallengerAsync(database);
		}

		WorkCard created = ResultAssert.Succeeded(await new CardService(database.ContextFactory, database.Clock).CreateAsync(await InputAsync(database, challenge), Token));

		Assert.Equal(expected, created.Challenge);
		Assert.Equal((expected, 0), ((await TestData.FindCardAsync(database, created.Id))?.Challenge, created.Version));
	}

	[Theory]
	[InlineData(CardChallenge.ChallengersChoice)]
	[InlineData(CardChallenge.Always)]
	public async Task CreateAndUpdateAsync_OfAChallengedCardWithoutAChallenger_AreRefused(CardChallenge challenge)
	{
		await using TestDatabase database = new();
		WorkCard card = await TestData.AddCardAsync(database, "Existing");
		CardService service = new(database.ContextFactory, database.Clock);

		Assert.Equal(NoChallengerMessage, ResultAssert.Failed(await service.CreateAsync(await InputAsync(database, challenge), Token)));
		Assert.Equal(NoChallengerMessage, ResultAssert.Failed(await service.UpdateAsync(card.Id, await InputAsync(database, challenge), Token)));

		await CardAssert.UnchangedAsync(database, card, expectedCardCount: 1);
	}

	[Fact]
	public async Task CreateAsync_OfAnUndefinedSetting_IsRefused()
	{
		await using TestDatabase database = new();

		Assert.Equal("Challenge is not recognized.", ResultAssert.Failed(await new CardService(database.ContextFactory, database.Clock).CreateAsync(await InputAsync(database, (CardChallenge)99), Token)));
	}

	[Fact]
	public async Task UpdateAsync_WithoutASetting_KeepsTheOneTheCardHas()
	{
		await using TestDatabase database = new();
		await AddChallengerAsync(database);
		WorkCard card = await TestData.AddCardAsync(database, "Existing", challenge: CardChallenge.Always);

		ResultAssert.Succeeded(await new CardService(database.ContextFactory, database.Clock).UpdateAsync(card.Id, await InputAsync(database, null), Token));

		Assert.Equal(CardChallenge.Always, (await TestData.FindCardAsync(database, card.Id))?.Challenge);
	}

	[Fact]
	public async Task UpdateAsync_OfOnlyTheSetting_KeepsTheStageAStoppedCardResumesAt()
	{
		await using TestDatabase database = new();
		await AddChallengerAsync(database);
		WorkCard card = await TestData.AddCardAsync(database, "Card", state: CardState.Error, resumeRound: RoundKind.Challenge, challenge: CardChallenge.Always);

		ResultAssert.Succeeded(await new CardService(database.ContextFactory, database.Clock).UpdateAsync(card.Id, await InputAsync(database, CardChallenge.Never), Token));

		WorkCard? stored = await TestData.FindCardAsync(database, card.Id);
		Assert.Equal((CardChallenge.Never, RoundKind.Challenge, card.Version + 1), (stored?.Challenge, stored?.ResumeRound, stored?.Version));
	}

	[Theory]
	[InlineData(null)]
	[InlineData(CardChallenge.Always)]
	public async Task CreateAsync_WhenTheChallengerIsRemovedJustBeforeItsTransaction_NeverStoresAChallengedCard(CardChallenge? challenge)
	{
		ConcurrentWriteInterceptor interceptor = ConcurrentWriteInterceptor.BeforeTransaction();
		await using TestDatabase database = new(interceptor);
		await AddChallengerAsync(database);
		CardInput input = await InputAsync(database, challenge);
		AgentService agents = new(database.ContextFactory, database.Clock);
		interceptor.Arm(async () => ResultAssert.Succeeded(await agents.SetChallengerAsync(null, Token)));

		var result = await new CardService(database.ContextFactory, database.Clock).CreateAsync(input, Token);

		interceptor.AssertFired();
		if (challenge is null)
		{
			Assert.Equal(CardChallenge.Never, (await TestData.FindCardAsync(database, ResultAssert.Succeeded(result).Id))?.Challenge);
		}
		else
		{
			Assert.Equal(NoChallengerMessage, ResultAssert.Failed(result));
			Assert.Equal(0, await TestData.CountCardsAsync(database));
		}
	}

	[Fact]
	public async Task UpdateAsync_WhenTheChallengerIsRemovedJustBeforeItsTransaction_IsRefused()
	{
		ConcurrentWriteInterceptor interceptor = ConcurrentWriteInterceptor.BeforeTransaction();
		await using TestDatabase database = new(interceptor);
		await AddChallengerAsync(database);
		WorkCard card = await TestData.AddCardAsync(database, "Card");
		CardInput input = await InputAsync(database, CardChallenge.Always);
		AgentService agents = new(database.ContextFactory, database.Clock);
		interceptor.Arm(async () => ResultAssert.Succeeded(await agents.SetChallengerAsync(null, Token)));

		Assert.Equal(NoChallengerMessage, ResultAssert.Failed(await new CardService(database.ContextFactory, database.Clock).UpdateAsync(card.Id, input, Token)));

		interceptor.AssertFired();
		await CardAssert.UnchangedAsync(database, card, expectedCardCount: 1);
	}
}
