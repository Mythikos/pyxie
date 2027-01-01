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

/// <summary>The agent editor gives and takes the challenger role with a checkbox. Losing the challenger of cards asks first, whether by saving or by deleting. What the service refuses shows in the editor, which stays open.</summary>
public sealed class AgentEditorChallengerTests
{
	private const string ChallengeLabel = "Challenges work before merge";
	private const string Notice = "1 card that is not complete will no longer be challenged.";
	private const string Refusal = "Agent 'Breaker' is the challenger, and 1 card that is not complete must always be challenged. Choose another challenger first, or change those cards.";

	[Fact]
	public async Task SavingANewAgentWithTheRoleTickedStoresItAsTheChallenger()
	{
		await using TestDatabase database = new();
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentEditor>(new Dictionary<string, object?> { ["Visible"] = true });
		Assert.Null((await host.FindCheckboxAsync(ChallengeLabel)).Attribute("checked"));
		await host.TypeAsync(await host.FindFieldAsync("_model.Name"), "Breaker");

		await host.SetCheckedAsync(await host.FindCheckboxAsync(ChallengeLabel), true);
		await host.ClickAsync(await host.FindButtonAsync("Save"));

		Agent saved = await ReadTheOnlyAgentAsync(database);
		Assert.True(saved.CanChallenge, "The agent should have been saved as the challenger.");
		Assert.False(saved.CanMerge, "Ticking one role should not tick the other.");
	}

	// Save and Delete ask in the same place with the same sentence; a delete asks once.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task LosingTheChallengerOfCards_AsksOnceAndThenChangesThemAndMakesOpenBoardsReadThemAgain(bool deleting)
	{
		await using TestDatabase database = new();
		(Agent stored, WorkCard card) = await AddChallengerAndCardAsync(database);
		GateStubJsRuntime browser = new();
		await using ServiceProvider services = GateRenderHost.CreateServices(database, jsRuntime: browser);
		int announced = 0;
		services.GetRequiredService<PipelineActivity>().CardsChanged += () => announced++;
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentEditor>(Editing(stored));

		await LoseChallengerAsync(host, deleting);

		Assert.Equal([Notice], await host.AlertsAsync());
		Assert.Equal((await host.FindButtonAsync(CancelLabel(deleting))).ReferenceId, FocusedId(browser));
		Assert.True((await TestData.FindAgentAsync(database, stored.Id))!.CanChallenge, "Nothing is written before the person confirms.");
		Assert.Equal(CardChallenge.ChallengersChoice, (await TestData.FindCardAsync(database, card.Id))!.Challenge);
		Assert.Equal(0, announced);

		await host.ClickAsync(await host.FindButtonAsync(ConfirmLabel(deleting)));

		Assert.Empty(await host.AlertsAsync());
		Agent? left = await TestData.FindAgentAsync(database, stored.Id);
		Assert.Equal(deleting, left is null);
		Assert.False(left?.CanChallenge ?? false, "Confirming takes the role away.");
		Assert.Equal(CardChallenge.Never, (await TestData.FindCardAsync(database, card.Id))!.Challenge);
		Assert.Equal(1, announced);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task CancellingTheQuestion_KeepsTheEditsAndChangesNothing(bool deleting)
	{
		await using TestDatabase database = new();
		(Agent stored, WorkCard card) = await AddChallengerAndCardAsync(database);
		GateStubJsRuntime browser = new();
		await using ServiceProvider services = GateRenderHost.CreateServices(database, jsRuntime: browser);
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentEditor>(Editing(stored));
		await host.TypeAsync(await host.FindFieldAsync("_model.Name"), "Renamed");
		await LoseChallengerAsync(host, deleting);

		await host.ClickAsync(await host.FindButtonAsync(CancelLabel(deleting)));

		Assert.Empty(await host.AlertsAsync());
		Assert.True(await host.IsModalOpenAsync(), "Cancel returns to the form.");
		Assert.Equal("Renamed", (await host.FindFieldAsync("_model.Name")).Attribute("value"));
		Assert.Equal(deleting ? "true" : null, (await host.FindCheckboxAsync(ChallengeLabel)).Attribute("checked"));
		Assert.Equal((await host.FindButtonAsync(deleting ? "Delete" : "Save")).ReferenceId, FocusedId(browser));
		Agent kept = (await TestData.FindAgentAsync(database, stored.Id))!;
		Assert.Equal(("Breaker", true), (kept.Name, kept.CanChallenge));
		Assert.Equal(CardChallenge.ChallengersChoice, (await TestData.FindCardAsync(database, card.Id))!.Challenge);
	}

	[Theory]
	[InlineData(false, false)]
	[InlineData(false, true)]
	[InlineData(true, false)]
	[InlineData(true, true)]
	public async Task ConfirmingAfterTheCardsChanged_ChangesNothingAndAsksAgain(bool deleting, bool sameCount)
	{
		await using TestDatabase database = new();
		(Agent stored, WorkCard shown) = await AddChallengerAndCardAsync(database);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentEditor>(Editing(stored));
		await LoseChallengerAsync(host, deleting);
		if (sameCount)
		{
			ResultAssert.Succeeded(await new CardService(database.ContextFactory, database.Clock).DeleteAsync(shown.Id, TestContext.Current.CancellationToken));
		}

		WorkCard late = await TestData.AddCardAsync(database, "Late", workerAgentId: shown.WorkerAgentId, challenge: CardChallenge.ChallengersChoice);

		await host.ClickAsync(await host.FindButtonAsync(ConfirmLabel(deleting)));

		Assert.Equal([sameCount ? Notice : "2 cards that are not complete will no longer be challenged."], await host.AlertsAsync());
		Assert.True((await TestData.FindAgentAsync(database, stored.Id))!.CanChallenge, "What was not shown is not confirmed.");
		Assert.Equal(CardChallenge.ChallengersChoice, (await TestData.FindCardAsync(database, late.Id))!.Challenge);

		await host.ClickAsync(await host.FindButtonAsync(ConfirmLabel(deleting)));

		Assert.Empty(await host.AlertsAsync());
		Assert.Equal(CardChallenge.Never, (await TestData.FindCardAsync(database, late.Id))!.Challenge);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task LosingTheChallenger_WhenTheFirstCardArrivesAfterThePreview_AsksInsteadOfWriting(bool deleting)
	{
		ConcurrentWriteInterceptor interceptor = ConcurrentWriteInterceptor.BeforeTransaction();
		await using TestDatabase database = new(interceptor);
		Agent worker = await TestData.EnsureDefaultAgentAsync(database);
		Agent stored = await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: false, canChallenge: true);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentEditor>(Editing(stored));
		interceptor.Arm(async () => await TestData.AddCardAsync(database, "Late", workerAgentId: worker.Id, challenge: CardChallenge.ChallengersChoice));

		await LoseChallengerAsync(host, deleting);
		if (deleting)
		{
			Assert.Empty(await host.AlertsAsync());
			await host.ClickAsync(await host.FindButtonAsync(ConfirmLabel(deleting)));
		}

		interceptor.AssertFired();
		Assert.Equal([Notice], await host.AlertsAsync());
		await host.FindButtonAsync(ConfirmLabel(deleting));
		Assert.True((await TestData.FindAgentAsync(database, stored.Id))!.CanChallenge, "Nothing is written before the person confirms.");
	}

	[Fact]
	public async Task ClearingTheRoleWhenNoCardWouldChange_SavesAtOnce()
	{
		await using TestDatabase database = new();
		Agent stored = await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: false, canChallenge: true);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentEditor>(Editing(stored));

		await LoseChallengerAsync(host, deleting: false);

		Assert.Empty(await host.AlertsAsync());
		Assert.False((await ReadTheOnlyAgentAsync(database)).CanChallenge, "Clearing the role should save the agent without it.");
	}

	[Fact]
	public async Task TickingTheRoleAgainWhileAsked_WithdrawsTheQuestion()
	{
		await using TestDatabase database = new();
		(Agent stored, _) = await AddChallengerAndCardAsync(database);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentEditor>(Editing(stored));
		await LoseChallengerAsync(host, deleting: false);

		await host.SetCheckedAsync(await host.FindCheckboxAsync(ChallengeLabel), true);

		Assert.Empty(await host.AlertsAsync());
		await host.FindButtonAsync("Save");
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task LosingTheChallengerWhileACardMustAlwaysBeChallenged_ShowsTheMessageAndKeepsTheEditorOpen(bool deleting)
	{
		await using TestDatabase database = new();
		Agent worker = await TestData.EnsureDefaultAgentAsync(database);
		Agent stored = await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: false, canChallenge: true);
		await TestData.AddCardAsync(database, "Fix it", workerAgentId: worker.Id, challenge: CardChallenge.Always);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		int announced = 0;
		services.GetRequiredService<PipelineActivity>().CardsChanged += () => announced++;
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentEditor>(Editing(stored));

		await LoseChallengerAsync(host, deleting);
		if (deleting)
		{
			await host.ClickAsync(await host.FindButtonAsync(ConfirmLabel(deleting)));
		}

		Assert.Equal([Refusal], await host.AlertsAsync());
		Assert.True(await host.IsModalOpenAsync(), "A refused change should keep the editor open.");
		Assert.True((await TestData.FindAgentAsync(database, stored.Id))!.CanChallenge, "A refused change should store nothing.");
		Assert.Equal(0, announced);
	}

	private static string CancelLabel(bool deleting) => deleting ? "Cancel deleting Breaker" : "Cancel saving Breaker";

	private static string ConfirmLabel(bool deleting) => deleting ? "Confirm deleting Breaker" : "Confirm saving Breaker";

	// Takes the challenger away up to the point where the editor asks: by deleting the agent, or by saving it without the role.
	private static async Task LoseChallengerAsync(GateInteractiveHost host, bool deleting)
	{
		if (deleting)
		{
			await host.ClickAsync(await host.FindButtonAsync("Delete"));
			return;
		}

		await host.SetCheckedAsync(await host.FindCheckboxAsync(ChallengeLabel), false);
		await host.ClickAsync(await host.FindButtonAsync("Save"));
	}

	private static async Task<(Agent Challenger, WorkCard Card)> AddChallengerAndCardAsync(TestDatabase database)
	{
		Agent worker = await TestData.EnsureDefaultAgentAsync(database);
		Agent challenger = await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: false, canChallenge: true);

		return (challenger, await TestData.AddCardAsync(database, "Fix it", workerAgentId: worker.Id, challenge: CardChallenge.ChallengersChoice));
	}

	private static string? FocusedId(GateStubJsRuntime browser)
	{
		return Assert.IsType<ElementReference>(browser.Calls.Last(call => call.Identifier == GateStubJsRuntime.FocusIdentifier).Arguments[0]).Id;
	}

	private static Dictionary<string, object?> Editing(Agent agent)
	{
		return new Dictionary<string, object?> { ["Visible"] = true, ["Agent"] = agent };
	}

	private static async Task<Agent> ReadTheOnlyAgentAsync(TestDatabase database)
	{
		return Assert.Single(await new AgentService(database.ContextFactory, database.Clock).ListAsync(TestContext.Current.CancellationToken));
	}
}
