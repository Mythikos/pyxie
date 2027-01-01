using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services;
using Pyxie.Tests.Support;
using Pyxie.Tests.Web.Rendering;

using Xunit;

namespace Pyxie.Tests.Web;

/// <summary>A project whose challenger is Alice, with Bob ready to take the role over while a page still shows her: what the tests of losing the challenger in the agents table and in the agent editor share.</summary>
internal sealed class ReplacedChallengerRig : IAsyncDisposable
{
	private readonly AgentService _otherTab;
	private readonly List<WorkCard> _cards = [];

	private ReplacedChallengerRig(TestDatabase database, Agent alice, Agent bob)
	{
		Database = database;
		Alice = alice;
		Bob = bob;
		_otherTab = new AgentService(database.ContextFactory, database.Clock);
		Agents = new RacingAgentService(new AgentService(database.ContextFactory, database.Clock));
		Services = GateRenderHost.CreateServices(database, Agents, jsRuntime: Browser);
		Page = new GateInteractiveHost(Services);
	}

	public TestDatabase Database { get; }

	public Agent Alice { get; }

	public Agent Bob { get; }

	/// <summary>Gets the service the page uses.</summary>
	public RacingAgentService Agents { get; }

	/// <summary>Gets the browser, which records the calls that set the focus.</summary>
	public GateStubJsRuntime Browser { get; } = new();

	public ServiceProvider Services { get; }

	public GateInteractiveHost Page { get; }

	public static async Task<ReplacedChallengerRig> CreateAsync()
	{
		TestDatabase database = new();
		Agent alice = await AgentTestData.AddAsync(database, "Alice", canWork: true, canReview: true, canMerge: false, canChallenge: true);
		Agent bob = await AgentTestData.AddAsync(database, "Bob", canWork: true, canReview: true, canMerge: false);

		return new ReplacedChallengerRig(database, alice, bob);
	}

	/// <summary>Adds an unfinished card that losing the challenger would change.</summary>
	public async Task<WorkCard> AddCardAsync(string name)
	{
		WorkCard card = await TestData.AddCardAsync(Database, name, workerAgentId: Bob.Id, challenge: CardChallenge.ChallengersChoice);
		_cards.Add(card);

		return card;
	}

	/// <summary>Completes every card added so far, so losing the challenger would change none.</summary>
	public async Task CompleteCardsAsync()
	{
		await using ProjectDbContext context = await Database.ContextFactory.CreateDbContextAsync(TestContext.Current.CancellationToken);
		await context.Cards.ExecuteUpdateAsync(changes => changes.SetProperty(card => card.Lane, CardLane.Complete), TestContext.Current.CancellationToken);
		foreach (WorkCard card in _cards)
		{
			card.Lane = CardLane.Complete;
		}
	}

	/// <summary>Gives the role to an agent, or takes it from everyone, in another tab.</summary>
	public async Task SetChallengerElsewhereAsync(Agent? agent)
	{
		await _otherTab.ReplaceChallengerAsync(agent?.Id);
	}

	/// <summary>Arranges the cards a removal would change now, after one was shown: none, as many, or more.</summary>
	public async Task ChangeCardsAsync(int affected)
	{
		if (affected == 0)
		{
			await CompleteCardsAsync();
		}

		for (int index = 1; index < affected; index++)
		{
			await AddCardAsync($"Late {index}");
		}
	}

	/// <summary>Asserts that Bob is the challenger and that no card differs from how it was arranged.</summary>
	public async Task AssertBobKeepsTheRoleAsync()
	{
		IReadOnlyList<Agent> agents = await _otherTab.ListAsync(TestContext.Current.CancellationToken);
		Assert.Equal(["Bob"], agents.Where(agent => agent.CanChallenge).Select(agent => agent.Name));
		await AssertNoCardChangedAsync();
	}

	/// <summary>Asserts that no card differs from how it was arranged.</summary>
	public async Task AssertNoCardChangedAsync()
	{
		foreach (WorkCard card in _cards)
		{
			await CardAssert.UnchangedAsync(Database, card, _cards.Count);
		}
	}

	/// <summary>Gets the name of the project's challenger, or <see langword="null"/> when it has none.</summary>
	public async Task<string?> ChallengerAsync()
	{
		return (await _otherTab.ListAsync(TestContext.Current.CancellationToken)).SingleOrDefault(agent => agent.CanChallenge)?.Name;
	}

	public async ValueTask DisposeAsync()
	{
		await using TestDatabase database = Database;
		await using ServiceProvider services = Services;
		await using GateInteractiveHost page = Page;
	}
}
