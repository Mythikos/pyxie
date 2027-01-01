using Pyxie.Web.Components.Settings;

using Xunit;

namespace Pyxie.Tests.Web;

/// <summary>Saving an agent without the challenger role, or deleting it, takes the role from that agent and from no other, also when another agent got it while the editor was open.</summary>
public sealed class AgentEditorReplacedChallengerTests
{
	private const string BobMessage = "Agent 'Bob' is the challenger now, so nothing was changed.";
	private const string ChangedMessage = "These settings changed. Reload the item before trying again.";

	[Theory]
	[InlineData(false, 0)]
	[InlineData(false, 1)]
	[InlineData(false, 3)]
	[InlineData(true, 0)]
	[InlineData(true, 1)]
	[InlineData(true, 3)]
	public async Task Confirming_AfterAnotherAgentTookTheRole_ChangesNothing(bool deleting, int affected)
	{
		await using ReplacedChallengerRig rig = await StartAsync();
		await rig.AddCardAsync("Shown");
		await LoseChallengerAsync(rig, deleting);
		await rig.SetChallengerElsewhereAsync(rig.Bob);
		await rig.ChangeCardsAsync(affected);

		await ConfirmAsync(rig, deleting);

		await AssertRefusedAsync(rig, ChangedMessage);
		Assert.Equal(1, rig.Agents.Writes);
	}

	[Theory]
	[InlineData(false, 0)]
	[InlineData(false, 1)]
	[InlineData(true, 0)]
	[InlineData(true, 1)]
	public async Task LosingTheRole_AfterAnotherAgentTookIt_ChangesNothingAndNamesThatAgent(bool deleting, int affected)
	{
		await using ReplacedChallengerRig rig = await StartAsync();
		await rig.SetChallengerElsewhereAsync(rig.Bob);
		if (affected > 0)
		{
			await rig.AddCardAsync("Late");
		}

		await LoseChallengerAsync(rig, deleting);
		if (deleting)
		{
			await ConfirmAsync(rig, deleting);
		}

		await AssertRefusedAsync(rig, BobMessage);
		Assert.Equal(0, rig.Agents.Writes);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task Confirming_WhenAnotherAgentTakesTheRoleRightAfterTheRefusal_ChangesNothingAndNamesThatAgent(bool deleting)
	{
		await using ReplacedChallengerRig rig = await StartAsync();
		await rig.AddCardAsync("Shown");
		await LoseChallengerAsync(rig, deleting);
		await rig.CompleteCardsAsync();
		rig.Agents.BeforePreview = () => rig.SetChallengerElsewhereAsync(rig.Bob);

		await ConfirmAsync(rig, deleting);

		await AssertRefusedAsync(rig, BobMessage);
		Assert.Equal(1, rig.Agents.Writes);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task LosingTheRole_AfterItWasTakenAwayElsewhere_SaysTheAgentChanged(bool deleting)
	{
		await using ReplacedChallengerRig rig = await StartAsync();
		await rig.SetChallengerElsewhereAsync(null);
		await rig.AddCardAsync("Late");

		await LoseChallengerAsync(rig, deleting);
		if (deleting)
		{
			await ConfirmAsync(rig, deleting);
		}

		Assert.Equal([ChangedMessage], await rig.Page.AlertsAsync());
		Assert.Null(await rig.ChallengerAsync());
		await rig.AssertNoCardChangedAsync();
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task Confirming_AfterTheCardsWereCompleted_GoesThroughWithoutAskingAgain(bool deleting)
	{
		await using ReplacedChallengerRig rig = await StartAsync();
		await rig.AddCardAsync("Shown");
		await LoseChallengerAsync(rig, deleting);
		await rig.CompleteCardsAsync();

		await ConfirmAsync(rig, deleting);

		Assert.Empty(await rig.Page.AlertsAsync());
		Assert.Null(await rig.ChallengerAsync());
		await rig.AssertNoCardChangedAsync();
		Assert.Equal(2, rig.Agents.Writes);
	}

	[Fact]
	public async Task ConfirmingADelete_AfterTheRoleCameBackSinceTheDeleteWasPressed_GoesThrough()
	{
		await using ReplacedChallengerRig rig = await StartAsync();
		await rig.SetChallengerElsewhereAsync(rig.Bob);
		await LoseChallengerAsync(rig, deleting: true);
		await rig.SetChallengerElsewhereAsync(rig.Alice);

		await ConfirmAsync(rig, deleting: true);

		Assert.Empty(await rig.Page.AlertsAsync());
		Assert.Null(await rig.ChallengerAsync());
	}

	// A card that comes before every write and is completed before every preview keeps the preview free of anything to ask.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task LosingTheRole_WhileTheCardsChangeAroundEveryWrite_StopsAfterOneRetry(bool deleting)
	{
		await using ReplacedChallengerRig rig = await StartAsync();
		rig.Agents.BeforePreview = rig.CompleteCardsAsync;
		rig.Agents.BeforeWrite = () => rig.Agents.Writes > 20 ? throw new InvalidOperationException("The write is retried without end.") : rig.AddCardAsync($"Late {rig.Agents.Writes}");

		await LoseChallengerAsync(rig, deleting);
		if (deleting)
		{
			await ConfirmAsync(rig, deleting);
		}

		Assert.Equal(2, rig.Agents.Writes);
		Assert.Equal("Alice", await rig.ChallengerAsync());
		await rig.AssertNoCardChangedAsync();
		Assert.Contains("nothing was changed", Assert.Single(await rig.Page.AlertsAsync()), StringComparison.Ordinal);
	}

	private static async Task<ReplacedChallengerRig> StartAsync()
	{
		ReplacedChallengerRig rig = await ReplacedChallengerRig.CreateAsync();
		await rig.Page.StartAsync<AgentEditor>(new Dictionary<string, object?> { ["Visible"] = true, ["Agent"] = rig.Alice });

		return rig;
	}

	// Takes the challenger away up to the point where the editor asks: by deleting the agent, or by saving it without the role.
	private static async Task LoseChallengerAsync(ReplacedChallengerRig rig, bool deleting)
	{
		if (!deleting)
		{
			await rig.Page.SetCheckedAsync(await rig.Page.FindCheckboxAsync("Challenges work before merge"), false);
		}

		await rig.Page.ClickAsync(await rig.Page.FindButtonAsync(deleting ? "Delete" : "Save"));
	}

	private static async Task ConfirmAsync(ReplacedChallengerRig rig, bool deleting)
	{
		await rig.Page.ClickAsync(await rig.Page.FindButtonAsync(deleting ? "Confirm deleting Alice" : "Confirm saving Alice"));
	}

	private static async Task AssertRefusedAsync(ReplacedChallengerRig rig, string message)
	{
		await rig.AssertBobKeepsTheRoleAsync();
		Assert.NotNull(await Support.TestData.FindAgentAsync(rig.Database, rig.Alice.Id));
		Assert.Equal([message], await rig.Page.AlertsAsync());
		Assert.True(await rig.Page.IsModalOpenAsync(), "A refused change keeps the editor open.");
	}
}
