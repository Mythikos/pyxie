using Microsoft.Extensions.DependencyInjection;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services;
using Pyxie.Runtime.Orchestration;
using Pyxie.Tests.Support;
using Pyxie.Web.Components.Settings;

using Xunit;

namespace Pyxie.Tests.Web;

/// <summary>The agent editor gives and takes the challenger role with a checkbox. What the service refuses shows in the editor, which stays open.</summary>
public sealed class AgentEditorChallengerTests
{
	private const string ChallengeLabel = "Challenges work before merge";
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

	[Fact]
	public async Task ClearingTheRoleSavesItAndMakesOpenBoardsReadTheirCardsAgain()
	{
		await using TestDatabase database = new();
		Agent stored = await AgentTestData.AddAsync(database, "Breaker", canWork: true, canReview: true, canMerge: false, canChallenge: true);
		WorkCard card = await TestData.AddCardAsync(database, "Fix it", workerAgentId: stored.Id, challenge: CardChallenge.ChallengersChoice);
		await using ServiceProvider services = GateRenderHost.CreateServices(database);
		int announced = 0;
		services.GetRequiredService<PipelineActivity>().CardsChanged += () => announced++;
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<AgentEditor>(Editing(stored));
		Assert.Equal("true", (await host.FindCheckboxAsync(ChallengeLabel)).Attribute("checked"));

		await host.SetCheckedAsync(await host.FindCheckboxAsync(ChallengeLabel), false);
		await host.ClickAsync(await host.FindButtonAsync("Save"));

		Assert.False((await ReadTheOnlyAgentAsync(database)).CanChallenge, "Clearing the role should save the agent without it.");
		Assert.Equal(CardChallenge.Never, (await TestData.FindCardAsync(database, card.Id))!.Challenge);
		Assert.Equal(1, announced);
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

		if (deleting)
		{
			await host.ClickAsync(await host.FindButtonAsync("Delete"));
			await host.ClickAsync(await host.FindButtonAsync("Confirm deleting Breaker"));
		}
		else
		{
			await host.SetCheckedAsync(await host.FindCheckboxAsync(ChallengeLabel), false);
			await host.ClickAsync(await host.FindButtonAsync("Save"));
		}

		Assert.Equal([Refusal], await host.AlertsAsync());
		Assert.True(await host.IsModalOpenAsync(), "A refused change should keep the editor open.");
		Assert.True((await TestData.FindAgentAsync(database, stored.Id))!.CanChallenge, "A refused change should store nothing.");
		Assert.Equal(0, announced);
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
