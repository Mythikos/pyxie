using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services;
using Pyxie.Runtime.Orchestration;
using Pyxie.Tests.Support;
using Pyxie.Web.Components.Settings;

using Xunit;

namespace Pyxie.Tests.Web;

/// <summary>The challenger is one choice among the agents and None in the agents table. It saves at once, but None asks first when it would end the challenge of cards, and is refused while a card must always be challenged.</summary>
public sealed class AgentTableChallengerTests
{
	private const string None = "No agent challenges work before merge";
	private const string Notice = "1 card that is not complete will no longer be challenged.";

	[Fact]
	public async Task ChoosingAnAgent_MakesItTheOnlyChallengerAndLeavesTheCardsAndTheMergeAgentAlone()
	{
		await using TestDatabase database = new();
		await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: true, canChallenge: true);
		Agent claude = await AgentTestData.AddAsync(database, "Claude", canWork: true, canReview: true, canMerge: false);
		WorkCard card = await TestData.AddCardAsync(database, "Fix it", workerAgentId: claude.Id, challenge: CardChallenge.Always);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentTable>();

		await host.SetCheckedAsync(await host.FindRadioAsync(Label("Claude")), true);

		Assert.Empty(await host.AlertsAsync());
		Assert.Equal((false, true), await RolesAsync(database, "Breaker"));
		Assert.Equal((true, false), await RolesAsync(database, "Claude"));
		Assert.Equal("true", (await host.FindRadioAsync(Label("Claude"))).Attribute("checked"));
		Assert.Null((await host.FindRadioAsync(Label("Breaker"))).Attribute("checked"));
		Assert.Null((await host.FindRadioAsync(None)).Attribute("checked"));
		Assert.Equal(CardChallenge.Always, (await TestData.FindCardAsync(database, card.Id))!.Challenge);
	}

	[Fact]
	public async Task ChoosingNone_AsksFirstAndOnceConfirmedEndsTheChallengeOfUnfinishedCardsAndMakesOpenBoardsReadThemAgain()
	{
		await using TestDatabase database = new();
		Agent breaker = await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: false, canChallenge: true);
		WorkCard card = await TestData.AddCardAsync(database, "Fix it", workerAgentId: breaker.Id, challenge: CardChallenge.ChallengersChoice);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		int announced = 0;
		services.GetRequiredService<PipelineActivity>().CardsChanged += () => announced++;
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentTable>();

		await host.SetCheckedAsync(await host.FindRadioAsync(None), true);

		Assert.Equal([Notice], await host.AlertsAsync());
		Assert.Equal((true, false), await RolesAsync(database, "Breaker"));
		Assert.Equal(CardChallenge.ChallengersChoice, (await TestData.FindCardAsync(database, card.Id))!.Challenge);
		Assert.Equal(0, announced);

		await host.ClickAsync(await host.FindButtonAsync("Confirm removing the challenger"));

		Assert.Empty(await host.AlertsAsync());
		Assert.Equal((false, false), await RolesAsync(database, "Breaker"));
		Assert.Equal("true", (await host.FindRadioAsync(None)).Attribute("checked"));
		Assert.Equal(CardChallenge.Never, (await TestData.FindCardAsync(database, card.Id))!.Challenge);
		Assert.Equal(1, announced);
	}

	[Fact]
	public async Task ChoosingNoneThenCancelling_ChangesNothingAndTheRadiosShowTheStoredChoice()
	{
		await using TestDatabase database = new();
		Agent breaker = await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: false, canChallenge: true);
		WorkCard card = await TestData.AddCardAsync(database, "Fix it", workerAgentId: breaker.Id, challenge: CardChallenge.ChallengersChoice);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentTable>();
		List<object?> before = await RowKeysAsync(host);
		await host.SetCheckedAsync(await host.FindRadioAsync(None), true);

		await host.ClickAsync(await host.FindButtonAsync("Cancel removing the challenger"));

		Assert.Empty(await host.AlertsAsync());
		Assert.Equal((true, false), await RolesAsync(database, "Breaker"));
		Assert.Equal(CardChallenge.ChallengersChoice, (await TestData.FindCardAsync(database, card.Id))!.Challenge);
		Assert.NotEqual(before, await RowKeysAsync(host));
	}

	[Fact]
	public async Task PassingThroughNoneToAnAgent_ChangesNoCard()
	{
		await using TestDatabase database = new();
		Agent breaker = await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: false, canChallenge: true);
		WorkCard card = await TestData.AddCardAsync(database, "Fix it", workerAgentId: breaker.Id, challenge: CardChallenge.ChallengersChoice);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentTable>();
		await host.SetCheckedAsync(await host.FindRadioAsync(None), true);

		await host.SetCheckedAsync(await host.FindRadioAsync(Label("Breaker")), true);

		Assert.Empty(await host.AlertsAsync());
		Assert.Equal((true, false), await RolesAsync(database, "Breaker"));
		Assert.Equal(CardChallenge.ChallengersChoice, (await TestData.FindCardAsync(database, card.Id))!.Challenge);
	}

	[Fact]
	public async Task ChoosingNoneWhenNoCardWouldChange_SavesAtOnce()
	{
		await using TestDatabase database = new();
		Agent breaker = await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: false, canChallenge: true);
		await TestData.AddCardAsync(database, "Done", CardLane.Complete, workerAgentId: breaker.Id, challenge: CardChallenge.ChallengersChoice);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentTable>();

		await host.SetCheckedAsync(await host.FindRadioAsync(None), true);

		Assert.Empty(await host.AlertsAsync());
		Assert.Equal((false, false), await RolesAsync(database, "Breaker"));
	}

	[Fact]
	public async Task ChoosingNoneWhileACardMustAlwaysBeChallenged_ShowsTheMessageAndTheRadiosShowTheStoredChoice()
	{
		await using TestDatabase database = new();
		Agent breaker = await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: false, canChallenge: true);
		await TestData.AddCardAsync(database, "Fix it", workerAgentId: breaker.Id, challenge: CardChallenge.Always);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		int announced = 0;
		services.GetRequiredService<PipelineActivity>().CardsChanged += () => announced++;
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentTable>();
		List<object?> before = await RowKeysAsync(host);

		await host.SetCheckedAsync(await host.FindRadioAsync(None), true);

		Assert.Equal(["Agent 'Breaker' is the challenger, and 1 card that is not complete must always be challenged. Choose another challenger first, or change those cards."], await host.AlertsAsync());
		Assert.Equal((true, false), await RolesAsync(database, "Breaker"));
		Assert.Equal("true", (await host.FindRadioAsync(Label("Breaker"))).Attribute("checked"));
		Assert.Null((await host.FindRadioAsync(None)).Attribute("checked"));
		Assert.NotEqual(before, await RowKeysAsync(host));
		Assert.Equal(0, announced);
	}

	[Fact]
	public async Task ConfirmingNone_AfterMoreCardsWereAdded_ChangesNothingAndAsksAboutAllOfThem()
	{
		await using TestDatabase database = new();
		Agent breaker = await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: false, canChallenge: true);
		List<WorkCard> cards = [await TestData.AddCardAsync(database, "Shown", workerAgentId: breaker.Id, challenge: CardChallenge.ChallengersChoice)];
		GateStubJsRuntime browser = new();
		await using ServiceProvider services = GateRenderHost.CreateServices(database, jsRuntime: browser);
		int announced = 0;
		services.GetRequiredService<PipelineActivity>().CardsChanged += () => announced++;
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentTable>();
		await host.SetCheckedAsync(await host.FindRadioAsync(None), true);
		Assert.Equal([Notice], await host.AlertsAsync());
		Assert.DoesNotContain(browser.Calls, call => call.Identifier == GateStubJsRuntime.FocusIdentifier);
		for (int index = 0; index < 10; index++)
		{
			cards.Add(await TestData.AddCardAsync(database, $"Late {index}", workerAgentId: breaker.Id, challenge: CardChallenge.ChallengersChoice));
		}

		await host.ClickAsync(await host.FindButtonAsync("Confirm removing the challenger"));

		Assert.Equal(["11 cards that are not complete will no longer be challenged."], await host.AlertsAsync());
		Assert.Equal((true, false), await RolesAsync(database, "Breaker"));
		Assert.All(await ChallengesAsync(database, cards), challenge => Assert.Equal(CardChallenge.ChallengersChoice, challenge));
		Assert.Equal(0, announced);
		GateRenderedElement cancel = await host.FindButtonAsync("Cancel removing the challenger");
		Assert.Equal(cancel.ReferenceId, Assert.IsType<ElementReference>(browser.Calls.Last(call => call.Identifier == GateStubJsRuntime.FocusIdentifier).Arguments[0]).Id);

		await host.ClickAsync(await host.FindButtonAsync("Confirm removing the challenger"));

		Assert.Empty(await host.AlertsAsync());
		Assert.Equal((false, false), await RolesAsync(database, "Breaker"));
		Assert.All(await ChallengesAsync(database, cards), challenge => Assert.Equal(CardChallenge.Never, challenge));
		Assert.Equal(1, announced);
	}

	// The browser sends the second click of a double click to whatever stands there by then: the button as it was, or the question that took its place.
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ConfirmingNoneWithADoubleClick_NeverConfirmsTheQuestionThatFollows(bool secondClickReachesTheOldButton)
	{
		await using TestDatabase database = new();
		Agent breaker = await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: false, canChallenge: true);
		await TestData.AddCardAsync(database, "Shown", workerAgentId: breaker.Id, challenge: CardChallenge.ChallengersChoice);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentTable>();
		await host.SetCheckedAsync(await host.FindRadioAsync(None), true);
		WorkCard late = await TestData.AddCardAsync(database, "Late", workerAgentId: breaker.Id, challenge: CardChallenge.ChallengersChoice);
		GateRenderedElement confirm = await host.FindButtonAsync("Confirm removing the challenger");
		if (secondClickReachesTheOldButton)
		{
			await host.HoldAcknowledgementsAsync();
		}

		await host.ClickAsync(confirm);
		await host.ClickAsync(secondClickReachesTheOldButton ? confirm : await host.FindButtonAsync("Confirm removing the challenger"), clicks: 2);
		if (secondClickReachesTheOldButton)
		{
			await host.AcknowledgeAsync();
		}

		Assert.Equal(["2 cards that are not complete will no longer be challenged."], await host.AlertsAsync());
		Assert.Equal((true, false), await RolesAsync(database, "Breaker"));
		Assert.Equal(CardChallenge.ChallengersChoice, (await TestData.FindCardAsync(database, late.Id))!.Challenge);
	}

	[Fact]
	public async Task ChoosingNone_WhenTheFirstCardArrivesAfterThePreview_AsksInsteadOfSaving()
	{
		ConcurrentWriteInterceptor interceptor = ConcurrentWriteInterceptor.BeforeTransaction();
		await using TestDatabase database = new(interceptor);
		Agent breaker = await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: false, canChallenge: true);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentTable>();
		interceptor.Arm(async () => await TestData.AddCardAsync(database, "Late", workerAgentId: breaker.Id, challenge: CardChallenge.ChallengersChoice));

		await host.SetCheckedAsync(await host.FindRadioAsync(None), true);

		interceptor.AssertFired();
		Assert.Equal([Notice], await host.AlertsAsync());
		Assert.Equal((true, false), await RolesAsync(database, "Breaker"));
	}

	[Fact]
	public async Task ConfirmingNone_AfterACardWasSetToAlways_ShowsTheRefusal()
	{
		await using TestDatabase database = new();
		Agent breaker = await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: false, canChallenge: true);
		await TestData.AddCardAsync(database, "Shown", workerAgentId: breaker.Id, challenge: CardChallenge.ChallengersChoice);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentTable>();
		await host.SetCheckedAsync(await host.FindRadioAsync(None), true);
		await TestData.AddCardAsync(database, "Late", workerAgentId: breaker.Id, challenge: CardChallenge.Always);

		await host.ClickAsync(await host.FindButtonAsync("Confirm removing the challenger"));

		Assert.Contains("must always be challenged", Assert.Single(await host.AlertsAsync()), StringComparison.Ordinal);
		Assert.Equal((true, false), await RolesAsync(database, "Breaker"));
	}

	private static string Label(string agent) => $"{agent} challenges work before merge";

	private static async Task<List<CardChallenge?>> ChallengesAsync(TestDatabase database, IEnumerable<WorkCard> cards)
	{
		List<CardChallenge?> challenges = [];
		foreach (WorkCard card in cards)
		{
			challenges.Add((await TestData.FindCardAsync(database, card.Id))?.Challenge);
		}

		return challenges;
	}

	private static async Task<(bool CanChallenge, bool CanMerge)> RolesAsync(TestDatabase database, string name)
	{
		Agent agent = (await new AgentService(database.ContextFactory, database.Clock).ListAsync(TestContext.Current.CancellationToken)).Single(agent => agent.Name == name);

		return (agent.CanChallenge, agent.CanMerge);
	}

	// The keys of the rows of the table body. A row with a new key is a new row in the browser.
	private static async Task<List<object?>> RowKeysAsync(GateInteractiveHost host)
	{
		return [.. (await host.FindElementsAsync("tr", row => row.Key is not null)).Select(row => row.Key)];
	}
}
