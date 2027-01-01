using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.ReadModels;
using Pyxie.Data.Services.Results;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Services;

/// <summary>Losing the challenger is confirmed for one challenger and exactly the cards that were shown. Clearing the role, editing the agent, and deleting it all check that inside their transaction, and a mismatch is a refusal a caller can recognize that leaves everything as it was.</summary>
public sealed class AgentServiceChallengerRemovalTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	private static Task<Agent> AddChallengerAsync(TestDatabase database)
	{
		return TestData.AddAgentAsync(database, "Chuck", canWork: false, canReview: false, canChallenge: true);
	}

	private static Task<WorkCard> AddChoiceAsync(TestDatabase database, string name, CardLane lane = CardLane.Queue)
	{
		return TestData.AddCardAsync(database, name, lane, challenge: CardChallenge.ChallengersChoice);
	}

	private static async Task<ChallengerRemoval> PreviewAsync(AgentService service, int agentId)
	{
		return ResultAssert.Succeeded(await service.PreviewClearingChallengerAsync(agentId, Token));
	}

	private static async Task<(ServiceRefusal Refusal, string? Error)> RemoveAsync(AgentService service, Agent challenger, string how, ChallengerRemovalConsent consent)
	{
		if (how == "edit")
		{
			ServiceResult<Agent> updated = await service.UpdateIfCurrentAsync(challenger.Id, AgentInput.From(challenger) with { CanChallenge = false }, SettingsRevision.Of(challenger), consent, Token);
			return (updated.Refusal, updated.Error);
		}

		ServiceResult result = how == "clear" ? await service.SetChallengerAsync(null, challenger.Id, consent, Token) : await service.DeleteIfCurrentAsync(challenger.Id, SettingsRevision.Of(challenger), consent, Token);
		return (result.Refusal, result.Error);
	}

	private static async Task AssertRefusedAsync(TestDatabase database, Agent challenger, (ServiceRefusal Refusal, string? Error) outcome, int expectedCardCount, params WorkCard[] cards)
	{
		Assert.Equal(ServiceRefusal.ChallengerRemovalNotConfirmed, outcome.Refusal);
		Assert.NotNull(outcome.Error);
		Assert.True((await TestData.FindAgentAsync(database, challenger.Id))?.CanChallenge, "A refused removal keeps the challenger.");
		foreach (WorkCard card in cards)
		{
			await CardAssert.UnchangedAsync(database, card, expectedCardCount);
		}
	}

	[Theory]
	[InlineData("clear")]
	[InlineData("edit")]
	[InlineData("delete")]
	public async Task ConfirmedRemoval_OfWhatWasShown_ChangesThoseCards(string how)
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		WorkCard card = await AddChoiceAsync(database, "Shown");
		AgentService service = new(database.ContextFactory, database.Clock);
		ChallengerRemoval shown = await PreviewAsync(service, challenger.Id);
		Assert.Equal("1 card that is not complete will no longer be challenged.", shown.Notice);

		Assert.Equal((ServiceRefusal.None, null), await RemoveAsync(service, challenger, how, ChallengerRemovalConsent.Confirmed(shown.Revision)));

		Assert.Equal(CardChallenge.Never, (await TestData.FindCardAsync(database, card.Id))?.Challenge);
		Assert.DoesNotContain(await service.ListAsync(Token), agent => agent.CanChallenge);
	}

	// The card arrives after every check a service could make before its transaction.
	[Theory]
	[InlineData("clear", true)]
	[InlineData("clear", false)]
	[InlineData("edit", true)]
	[InlineData("edit", false)]
	[InlineData("delete", true)]
	[InlineData("delete", false)]
	public async Task ConfirmedRemoval_WhenACardIsAddedJustBeforeItsTransaction_IsRefused(string how, bool anyShown)
	{
		ConcurrentWriteInterceptor interceptor = ConcurrentWriteInterceptor.BeforeTransaction();
		await using TestDatabase database = new(interceptor);
		Agent challenger = await AddChallengerAsync(database);
		if (anyShown)
		{
			await AddChoiceAsync(database, "Shown");
		}

		AgentService service = new(database.ContextFactory, database.Clock);
		ChallengerRemoval shown = await PreviewAsync(service, challenger.Id);
		Assert.Equal(anyShown ? 1 : 0, shown.CardCount);
		WorkCard? late = null;
		interceptor.Arm(async () => late = await AddChoiceAsync(database, "Late"));

		(ServiceRefusal, string?) outcome = await RemoveAsync(service, challenger, how, ChallengerRemovalConsent.Confirmed(shown.Revision));

		interceptor.AssertFired();
		await AssertRefusedAsync(database, challenger, outcome, anyShown ? 2 : 1, Assert.IsType<WorkCard>(late));
	}

	[Theory]
	[InlineData("clear")]
	[InlineData("edit")]
	[InlineData("delete")]
	public async Task ConfirmedRemoval_WhenAsManyOtherCardsWouldChange_IsRefused(string how)
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		WorkCard shownCard = await AddChoiceAsync(database, "Shown");
		AgentService service = new(database.ContextFactory, database.Clock);
		ChallengerRemoval shown = await PreviewAsync(service, challenger.Id);
		ResultAssert.Succeeded(await new CardService(database.ContextFactory, database.Clock).DeleteAsync(shownCard.Id, Token));
		WorkCard other = await AddChoiceAsync(database, "Other");
		Assert.Equal(shown.Notice, (await PreviewAsync(service, challenger.Id)).Notice);

		await AssertRefusedAsync(database, challenger, await RemoveAsync(service, challenger, how, ChallengerRemovalConsent.Confirmed(shown.Revision)), 1, other);
	}

	[Fact]
	public async Task ConfirmedClearing_AfterAnotherAgentBecameTheChallenger_IsRefused()
	{
		await using TestDatabase database = new();
		Agent first = await AddChallengerAsync(database);
		Agent second = await TestData.AddAgentAsync(database, "Second", canWork: true, canReview: true);
		WorkCard card = await AddChoiceAsync(database, "Card");
		AgentService service = new(database.ContextFactory, database.Clock);
		ChallengerRemoval shown = await PreviewAsync(service, first.Id);
		ResultAssert.Succeeded(await service.SetChallengerAsync(second.Id, first.Id, ChallengerRemovalConsent.NotConfirmed, Token));

		await AssertRefusedAsync(database, second, await RemoveAsync(service, second, "clear", ChallengerRemovalConsent.Confirmed(shown.Revision)), 1, card);
	}

	// Whatever the caller consented to about cards, and whether it clears the role or gives it to a third agent. A card that must always be challenged is no reason to talk about the replacement as if the caller meant it.
	[Theory]
	[InlineData(true, true, CardChallenge.ChallengersChoice)]
	[InlineData(true, true, CardChallenge.Always)]
	[InlineData(true, false, CardChallenge.ChallengersChoice)]
	[InlineData(true, false, CardChallenge.Always)]
	[InlineData(false, true, CardChallenge.ChallengersChoice)]
	[InlineData(false, true, CardChallenge.Always)]
	[InlineData(false, false, CardChallenge.ChallengersChoice)]
	[InlineData(false, false, CardChallenge.Always)]
	public async Task SetChallengerAsync_WhenAnAgentTheCallerDoesNotExpectTookTheRoleJustBefore_LeavesItTheRole(bool clears, bool expectsOne, CardChallenge challenge)
	{
		ConcurrentWriteInterceptor interceptor = ConcurrentWriteInterceptor.BeforeTransaction();
		await using TestDatabase database = new(interceptor);
		Agent? expected = expectsOne ? await AddChallengerAsync(database) : null;
		Agent replacement = await TestData.AddAgentAsync(database, "Replacement", canWork: true, canReview: true);
		Agent third = await TestData.AddAgentAsync(database, "Third", canWork: true, canReview: true);
		WorkCard card = await TestData.AddCardAsync(database, "Card", challenge: challenge);
		AgentService service = new(database.ContextFactory, database.Clock);
		interceptor.Arm(() => service.ReplaceChallengerAsync(replacement.Id));

		ServiceResult result = await service.SetChallengerAsync(clears ? null : third.Id, expected?.Id, ChallengerRemovalConsent.Unconditional, Token);

		interceptor.AssertFired();
		await AssertRefusedAsync(database, replacement, (result.Refusal, result.Error), 1, card);
		Assert.Equal("Agent 'Replacement' is the challenger now, so nothing was changed.", result.Error);
	}

	// Nobody loses the role against the caller's knowledge.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task SetChallengerAsync_WhenTheExpectedChallengerIsGone_StillGivesTheRole(bool alreadyGiven)
	{
		await using TestDatabase database = new();
		Agent expected = await AddChallengerAsync(database);
		Agent chosen = await TestData.AddAgentAsync(database, "Chosen", canWork: true, canReview: true);
		AgentService service = new(database.ContextFactory, database.Clock);
		await service.ReplaceChallengerAsync(alreadyGiven ? chosen.Id : null);

		ResultAssert.Succeeded(await service.SetChallengerAsync(chosen.Id, expected.Id, ChallengerRemovalConsent.NotConfirmed, Token));

		Assert.Equal(chosen.Id, Assert.Single(await service.ListAsync(Token), agent => agent.CanChallenge).Id);
	}

	[Theory]
	[InlineData("clear")]
	[InlineData("edit")]
	[InlineData("delete")]
	public async Task UnconfirmedRemoval_IsRefusedOnlyWhenItWouldChangeACard(string how)
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		WorkCard card = await AddChoiceAsync(database, "Card");
		AgentService service = new(database.ContextFactory, database.Clock);

		await AssertRefusedAsync(database, challenger, await RemoveAsync(service, challenger, how, ChallengerRemovalConsent.NotConfirmed), 1, card);

		ResultAssert.Succeeded(await new CardService(database.ContextFactory, database.Clock).DeleteAsync(card.Id, Token));
		await AddChoiceAsync(database, "Complete", CardLane.Complete);
		Assert.Equal((ServiceRefusal.None, null), await RemoveAsync(service, challenger, how, ChallengerRemovalConsent.NotConfirmed));
	}

	// A running pipeline moves cards and advances their versions all the time, which changes nothing about what was confirmed.
	[Fact]
	public async Task Preview_KeepsItsRevisionWhileTheSameCardsMoveOn()
	{
		await using PipelineRig rig = new();
		Agent challenger = await rig.AddChallengerAsync();
		WorkCard card = await rig.CreateCardAsync("Running");
		Assert.Equal(CardChallenge.ChallengersChoice, card.Challenge);
		ChallengerRemoval shown = await PreviewAsync(rig.Agents, challenger.Id);
		ResultAssert.Succeeded(await rig.Cards.UpdateAsync(card.Id, new CardInput("Renamed", card.Description, card.CategoryId, card.WorkerAgentId, card.ReviewerAgentId), Token));
		Assert.NotEqual(card.Version, ResultAssert.Succeeded(await rig.Cards.GetAsync(card.Id, Token)).Version);

		Assert.Equal(shown, await PreviewAsync(rig.Agents, challenger.Id));
	}

	// Neither the cards the challenger would leave unchallenged nor those that hold on to it are about the agent the person means.
	[Theory]
	[InlineData(null)]
	[InlineData(CardChallenge.ChallengersChoice)]
	[InlineData(CardChallenge.Always)]
	public async Task Preview_ForAnAgentThatIsNotTheChallenger_NamesTheChallengerAndChangesNoCard(CardChallenge? challenge)
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		Agent other = await TestData.AddAgentAsync(database, "Other", canWork: true, canReview: true);
		if (challenge is CardChallenge set)
		{
			await TestData.AddCardAsync(database, "Card", challenge: set);
		}

		ChallengerRemoval preview = await PreviewAsync(new AgentService(database.ContextFactory, database.Clock), other.Id);

		Assert.Equal((ChallengerHolder.AnotherAgent, challenger.Id, "Chuck", 0, null), (preview.Holder, preview.ChallengerId, preview.ChallengerName, preview.CardCount, preview.Notice));
	}

	[Fact]
	public async Task Preview_WhenNobodyIsTheChallenger_SaysSo()
	{
		await using TestDatabase database = new();
		Agent other = await TestData.AddAgentAsync(database, "Other", canWork: true, canReview: true);
		await AddChoiceAsync(database, "Card");

		ChallengerRemoval preview = await PreviewAsync(new AgentService(database.ContextFactory, database.Clock), other.Id);

		Assert.Equal((ChallengerHolder.Nobody, null, null, 0, null), (preview.Holder, preview.ChallengerId, preview.ChallengerName, preview.CardCount, preview.Notice));
	}

	// Also when taking the role from the challenger would change no card, where a caller that confirmed nothing may go on.
	[Theory]
	[InlineData("clear", true, false)]
	[InlineData("clear", true, true)]
	[InlineData("clear", false, false)]
	[InlineData("edit", true, false)]
	[InlineData("edit", true, true)]
	[InlineData("edit", false, false)]
	[InlineData("delete", true, false)]
	[InlineData("delete", true, true)]
	[InlineData("delete", false, false)]
	public async Task APreviewForAnAgentThatIsNotTheChallenger_IsNoConsentToTakeTheRoleFromTheOneThatIs(string how, bool replaced, bool anyCard)
	{
		await using TestDatabase database = new();
		Agent meant = await TestData.AddAgentAsync(database, "Meant", canWork: true, canReview: true);
		Agent? challenger = replaced ? await AddChallengerAsync(database) : null;
		WorkCard[] cards = anyCard ? [await AddChoiceAsync(database, "Card")] : [];
		AgentService service = new(database.ContextFactory, database.Clock);
		ChallengerRemoval preview = await PreviewAsync(service, meant.Id);
		challenger ??= await AddChallengerAsync(database);

		await AssertRefusedAsync(database, challenger, await RemoveAsync(service, challenger, how, ChallengerRemovalConsent.Confirmed(preview.Revision)), cards.Length, cards);
	}
}
