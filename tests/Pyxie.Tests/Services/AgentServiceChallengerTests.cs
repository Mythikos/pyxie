using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Services;

/// <summary>A project has at most one challenger. Giving it one, or another one, changes no card. Leaving it without one stops challenging the unfinished cards that left it to the challenger, and is refused while an unfinished card must be challenged, however the role is taken away.</summary>
public sealed class AgentServiceChallengerTests
{
	private const string KeepMessage = "Agent 'Chuck' is the challenger, and 1 card that is not complete must always be challenged. Choose another challenger first, or change those cards.";

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	private static Task<Agent> AddChallengerAsync(TestDatabase database, string name = "Chuck")
	{
		return TestData.AddAgentAsync(database, name, canWork: false, canReview: false, canChallenge: true);
	}

	// The three ways a person takes the role away: clearing it, editing the agent, and deleting it.
	private static async Task<string?> RemoveAsync(AgentService service, Agent challenger, string how)
	{
		return how switch
		{
			"clear" => (await service.SetChallengerAsync(null, challenger.Id, ChallengerRemovalConsent.Unconditional, Token)).Error,
			"edit" => (await service.UpdateAsync(challenger.Id, AgentInput.From(challenger) with { CanChallenge = false }, ChallengerRemovalConsent.Unconditional, Token)).Error,
			_ => (await service.DeleteAsync(challenger.Id, ChallengerRemovalConsent.Unconditional, Token)).Error,
		};
	}

	[Fact]
	public async Task SetChallengerAsync_MovesTheRoleBothWaysWithoutChangingACard()
	{
		await using TestDatabase database = new();
		Agent first = await AddChallengerAsync(database);
		Agent second = await TestData.AddAgentAsync(database, "Second", canWork: true, canReview: true);
		WorkCard always = await TestData.AddCardAsync(database, "Always", challenge: CardChallenge.Always);
		WorkCard choice = await TestData.AddCardAsync(database, "Choice", challenge: CardChallenge.ChallengersChoice);
		AgentService service = new(database.ContextFactory, database.Clock);
		database.Clock.Tick();

		foreach (Agent chosen in new[] { second, first, first })
		{
			await service.ReplaceChallengerAsync(chosen.Id);
			Assert.Equal(chosen.Id, Assert.Single(await service.ListAsync(Token), agent => agent.CanChallenge).Id);
		}

		await CardAssert.UnchangedAsync(database, always, expectedCardCount: 2);
		await CardAssert.UnchangedAsync(database, choice, expectedCardCount: 2);
	}

	[Fact]
	public async Task SetChallengerAsync_OfTheFirstChallenger_LeavesExistingCardsAlone()
	{
		await using TestDatabase database = new();
		Agent agent = await TestData.AddAgentAsync(database, "Agent", canWork: true, canReview: true);
		WorkCard card = await TestData.AddCardAsync(database, "Card");

		await new AgentService(database.ContextFactory, database.Clock).ReplaceChallengerAsync(agent.Id);

		await CardAssert.UnchangedAsync(database, card, expectedCardCount: 1);
	}

	[Fact]
	public async Task SetChallengerAsync_OfAMissingAgent_IsRefusedAndKeepsTheChallenger()
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		AgentService service = new(database.ContextFactory, database.Clock);

		ResultAssert.Failed(await service.SetChallengerAsync(challenger.Id + 100, challenger.Id, ChallengerRemovalConsent.Unconditional, Token));

		Assert.True((await TestData.FindAgentAsync(database, challenger.Id))?.CanChallenge, "A refused change keeps the role where it was.");
	}

	[Fact]
	public async Task CreateAndUpdateAsync_OfASecondChallenger_AreRefusedWithTheNameOfTheFirst()
	{
		await using TestDatabase database = new();
		await AddChallengerAsync(database);
		Agent other = await TestData.AddAgentAsync(database, "Other", canWork: true, canReview: true);
		AgentService service = new(database.ContextFactory, database.Clock);
		const string taken = "Agent 'Chuck' already challenges cards. Only one agent can.";

		Assert.Equal(taken, ResultAssert.Failed(await service.CreateAsync(AgentInput.From(other) with { Name = "New", CanChallenge = true }, Token)));
		Assert.Equal(taken, ResultAssert.Failed(await service.UpdateAsync(other.Id, AgentInput.From(other) with { CanChallenge = true }, ChallengerRemovalConsent.Unconditional, Token)));
	}

	[Theory]
	[InlineData("clear")]
	[InlineData("edit")]
	[InlineData("delete")]
	public async Task RemovingTheChallenger_StopsChallengingUnfinishedCardsThatLeftItToTheChallenger(string how)
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		WorkCard queued = await TestData.AddCardAsync(database, "Queued", challenge: CardChallenge.ChallengersChoice);
		WorkCard running = await TestData.AddCardAsync(database, "Running", CardLane.Challenge, challenge: CardChallenge.ChallengersChoice);
		WorkCard never = await TestData.AddCardAsync(database, "Never");
		WorkCard complete = await TestData.AddCardAsync(database, "Complete", CardLane.Complete, challenge: CardChallenge.ChallengersChoice);
		WorkCard closed = await TestData.AddCardAsync(database, "Closed", CardLane.Closed, challenge: CardChallenge.Always);
		DateTime now = database.Clock.Tick();

		Assert.Null(await RemoveAsync(new AgentService(database.ContextFactory, database.Clock), challenger, how));

		foreach (WorkCard card in new[] { queued, running })
		{
			WorkCard? stored = await TestData.FindCardAsync(database, card.Id);
			Assert.Equal((CardChallenge.Never, card.Version + 1, now), (stored?.Challenge, stored?.Version, stored?.UpdatedUtc));
		}

		await CardAssert.UnchangedAsync(database, never, expectedCardCount: 5);
		await CardAssert.UnchangedAsync(database, complete, expectedCardCount: 5);
		await CardAssert.UnchangedAsync(database, closed, expectedCardCount: 5);
	}

	[Theory]
	[InlineData("clear")]
	[InlineData("edit")]
	[InlineData("delete")]
	public async Task RemovingTheChallenger_IsRefusedWhileAnUnfinishedCardMustBeChallengedAndChangesNothing(string how)
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		WorkCard always = await TestData.AddCardAsync(database, "Always", challenge: CardChallenge.Always);
		WorkCard choice = await TestData.AddCardAsync(database, "Choice", challenge: CardChallenge.ChallengersChoice);
		database.Clock.Tick();

		Assert.Equal(KeepMessage, await RemoveAsync(new AgentService(database.ContextFactory, database.Clock), challenger, how));

		Assert.True((await TestData.FindAgentAsync(database, challenger.Id))?.CanChallenge, "A refused change keeps the challenger.");
		await CardAssert.UnchangedAsync(database, always, expectedCardCount: 2);
		await CardAssert.UnchangedAsync(database, choice, expectedCardCount: 2);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task CreateAndUpdateAsync_WhenAnotherCallerCreatesTheChallengerFirst_AreRefusedAndLeaveOneChallenger(bool create)
	{
		ConcurrentWriteInterceptor interceptor = ConcurrentWriteInterceptor.BeforeTransaction();
		await using TestDatabase database = new(interceptor);
		Agent other = await TestData.AddAgentAsync(database, "Other", canWork: true, canReview: true);
		AgentService service = new(database.ContextFactory, database.Clock);
		AgentInput wanted = AgentInput.From(other) with { CanChallenge = true };
		interceptor.Arm(async () => ResultAssert.Succeeded(await service.CreateAsync(wanted with { Name = "Chuck" }, Token)));

		string? error = create ? (await service.CreateAsync(wanted with { Name = "Late" }, Token)).Error : (await service.UpdateAsync(other.Id, wanted, ChallengerRemovalConsent.Unconditional, Token)).Error;

		interceptor.AssertFired();
		Assert.Equal("Agent 'Chuck' already challenges cards. Only one agent can.", error);
		Assert.Equal("Chuck", Assert.Single(await service.ListAsync(Token), agent => agent.CanChallenge).Name);
	}

	[Theory]
	[InlineData("edit")]
	[InlineData("delete")]
	public async Task RemovingAnAgentsRole_JustAfterAnotherAgentTookIt_ChangesNoCard(string how)
	{
		ConcurrentWriteInterceptor interceptor = ConcurrentWriteInterceptor.BeforeTransaction();
		await using TestDatabase database = new(interceptor);
		Agent challenger = await AddChallengerAsync(database);
		Agent second = await TestData.AddAgentAsync(database, "Second", canWork: true, canReview: true);
		WorkCard choice = await TestData.AddCardAsync(database, "Choice", challenge: CardChallenge.ChallengersChoice);
		AgentService service = new(database.ContextFactory, database.Clock);
		interceptor.Arm(() => service.ReplaceChallengerAsync(second.Id));

		Assert.Null(await RemoveAsync(service, challenger, how));

		interceptor.AssertFired();
		Assert.Equal(second.Id, Assert.Single(await service.ListAsync(Token), agent => agent.CanChallenge).Id);
		await CardAssert.UnchangedAsync(database, choice, expectedCardCount: 1);
	}

	[Theory]
	[InlineData("clear")]
	[InlineData("edit")]
	[InlineData("delete")]
	public async Task RemovingTheChallenger_SeesACardThatWasSetToAlwaysJustBeforeItsTransaction(string how)
	{
		ConcurrentWriteInterceptor interceptor = ConcurrentWriteInterceptor.BeforeTransaction();
		await using TestDatabase database = new(interceptor);
		Agent challenger = await AddChallengerAsync(database);
		WorkCard card = await TestData.AddCardAsync(database, "Card", challenge: CardChallenge.ChallengersChoice);
		AgentService service = new(database.ContextFactory, database.Clock);
		interceptor.Arm($"UPDATE \"Cards\" SET \"Challenge\" = {(int)CardChallenge.Always}");

		Assert.Equal(KeepMessage, await RemoveAsync(service, challenger, how));

		interceptor.AssertFired();
		Assert.Equal(CardChallenge.Always, (await TestData.FindCardAsync(database, card.Id))?.Challenge);
	}
}
