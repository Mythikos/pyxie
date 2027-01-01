using Microsoft.AspNetCore.Components;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Tests.Support;
using Pyxie.Web.Components.Settings;

using Xunit;

namespace Pyxie.Tests.Web;

/// <summary>None in the agents table takes the challenger role from the agent the table shows and from no other: whoever got the role meanwhile keeps it until a person, seeing that, chooses None again.</summary>
public sealed class AgentTableReplacedChallengerTests
{
	private const string None = "No agent challenges work before merge";
	private const string BobMessage = "Agent 'Bob' is the challenger now, so nothing was changed.";
	private const string Confirm = "Confirm removing the challenger";

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(3)]
	public async Task ConfirmingNone_AfterAnotherAgentTookTheRole_KeepsItAndNamesThatAgent(int affected)
	{
		await using ReplacedChallengerRig rig = await ReplacedChallengerRig.CreateAsync();
		await rig.AddCardAsync("Shown");
		await rig.Page.StartAsync<AgentTable>();
		await ChooseNoneAsync(rig);
		await rig.SetChallengerElsewhereAsync(rig.Bob);
		await rig.ChangeCardsAsync(affected);

		await rig.Page.ClickAsync(await rig.Page.FindButtonAsync(Confirm));

		await rig.AssertBobKeepsTheRoleAsync();
		Assert.Equal([BobMessage], await rig.Page.AlertsAsync());
		await AssertBobsRadioIsShownAndHasTheFocusAsync(rig);
		Assert.Equal(1, rig.Agents.Writes);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	public async Task ChoosingNone_AfterAnotherAgentTookTheRole_KeepsItUntilNoneIsChosenForThatAgent(int affected)
	{
		await using ReplacedChallengerRig rig = await ReplacedChallengerRig.CreateAsync();
		await rig.Page.StartAsync<AgentTable>();
		await rig.SetChallengerElsewhereAsync(rig.Bob);
		if (affected > 0)
		{
			await rig.AddCardAsync("Late");
		}

		await ChooseNoneAsync(rig);

		await rig.AssertBobKeepsTheRoleAsync();
		Assert.Equal([BobMessage], await rig.Page.AlertsAsync());
		Assert.Equal(0, rig.Agents.Writes);
		await AssertBobsRadioIsShownAndHasTheFocusAsync(rig);

		await ChooseNoneAsync(rig);
		if (affected > 0)
		{
			await rig.Page.ClickAsync(await rig.Page.FindButtonAsync(Confirm));
		}

		Assert.Empty(await rig.Page.AlertsAsync());
		Assert.Null(await rig.ChallengerAsync());
	}

	[Fact]
	public async Task ChoosingNone_WhileTheReplacementMustChallengeCards_SaysWhoTheChallengerIs()
	{
		await using ReplacedChallengerRig rig = await ReplacedChallengerRig.CreateAsync();
		await rig.Page.StartAsync<AgentTable>();
		await rig.SetChallengerElsewhereAsync(rig.Bob);
		await TestData.AddCardAsync(rig.Database, "Always", workerAgentId: rig.Bob.Id, challenge: CardChallenge.Always);

		await ChooseNoneAsync(rig);

		await rig.AssertBobKeepsTheRoleAsync();
		Assert.Equal([BobMessage], await rig.Page.AlertsAsync());
	}

	// Bob was not meant, so the message must not tell the person to replace him, as the one about his cards would.
	[Fact]
	public async Task ConfirmingNone_AfterAnotherAgentTookTheRoleAndMustChallengeACard_KeepsIt()
	{
		await using ReplacedChallengerRig rig = await ReplacedChallengerRig.CreateAsync();
		WorkCard shown = await rig.AddCardAsync("Shown");
		await rig.Page.StartAsync<AgentTable>();
		await ChooseNoneAsync(rig);
		await rig.SetChallengerElsewhereAsync(rig.Bob);
		WorkCard always = await TestData.AddCardAsync(rig.Database, "Always", workerAgentId: rig.Bob.Id, challenge: CardChallenge.Always);

		await rig.Page.ClickAsync(await rig.Page.FindButtonAsync(Confirm));

		Assert.Equal("Bob", await rig.ChallengerAsync());
		await CardAssert.UnchangedAsync(rig.Database, shown, 2);
		await CardAssert.UnchangedAsync(rig.Database, always, 2);
		Assert.Equal([BobMessage], await rig.Page.AlertsAsync());
	}

	// The role is taken only from the challenger the table showed, or from nobody when it showed none.
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ChoosingAnAgent_AfterAnotherAgentTookTheRole_KeepsItUntilTheAgentIsChosenInsteadOfThatOne(bool showsAlice)
	{
		await using ReplacedChallengerRig rig = await ReplacedChallengerRig.CreateAsync();
		await AgentTestData.AddAsync(rig.Database, "Carol", canWork: true, canReview: true, canMerge: false);
		await rig.AddCardAsync("Card");
		if (!showsAlice)
		{
			await rig.SetChallengerElsewhereAsync(null);
			await rig.AddCardAsync("Later card");
		}

		await rig.Page.StartAsync<AgentTable>();
		await rig.SetChallengerElsewhereAsync(rig.Bob);

		await rig.Page.SetCheckedAsync(await rig.Page.FindRadioAsync("Carol challenges work before merge"), true);

		Assert.Equal("Bob", await rig.ChallengerAsync());
		Assert.Equal([BobMessage], await rig.Page.AlertsAsync());
		await AssertBobsRadioIsShownAndHasTheFocusAsync(rig);

		await rig.Page.SetCheckedAsync(await rig.Page.FindRadioAsync("Carol challenges work before merge"), true);

		Assert.Equal("Carol", await rig.ChallengerAsync());
		Assert.Empty(await rig.Page.AlertsAsync());
	}

	[Fact]
	public async Task ConfirmingNone_AfterTheCardsWereCompleted_TakesTheRoleWithoutAskingAgain()
	{
		await using ReplacedChallengerRig rig = await ReplacedChallengerRig.CreateAsync();
		await rig.AddCardAsync("Shown");
		await rig.Page.StartAsync<AgentTable>();
		await ChooseNoneAsync(rig);
		await rig.CompleteCardsAsync();

		await rig.Page.ClickAsync(await rig.Page.FindButtonAsync(Confirm));

		Assert.Empty(await rig.Page.AlertsAsync());
		Assert.Null(await rig.ChallengerAsync());
		await rig.AssertNoCardChangedAsync();
		Assert.Equal(2, rig.Agents.Writes);
	}

	[Fact]
	public async Task ChoosingNone_AfterTheRoleWasTakenAwayElsewhere_SucceedsWithoutWriting()
	{
		await using ReplacedChallengerRig rig = await ReplacedChallengerRig.CreateAsync();
		await rig.Page.StartAsync<AgentTable>();
		await rig.SetChallengerElsewhereAsync(null);
		await rig.AddCardAsync("Late");

		await ChooseNoneAsync(rig);

		Assert.Empty(await rig.Page.AlertsAsync());
		Assert.Equal("true", (await rig.Page.FindRadioAsync(None)).Attribute("checked"));
		await rig.AssertNoCardChangedAsync();
		Assert.Equal(0, rig.Agents.Writes);
	}

	[Fact]
	public async Task ConfirmingNone_WhenTheRoleIsTakenAwayElsewhereRightAfterTheRefusal_SucceedsWithoutAnotherWrite()
	{
		await using ReplacedChallengerRig rig = await ReplacedChallengerRig.CreateAsync();
		await rig.AddCardAsync("Shown");
		await rig.Page.StartAsync<AgentTable>();
		await ChooseNoneAsync(rig);
		await rig.CompleteCardsAsync();
		rig.Agents.BeforePreview = () => rig.SetChallengerElsewhereAsync(null);

		await rig.Page.ClickAsync(await rig.Page.FindButtonAsync(Confirm));

		Assert.Empty(await rig.Page.AlertsAsync());
		Assert.Null(await rig.ChallengerAsync());
		Assert.Equal(1, rig.Agents.Writes);
	}

	[Fact]
	public async Task ChoosingNone_WhileTheRoleIsReassignedAroundEveryWrite_StopsAfterOneRetry()
	{
		await using ReplacedChallengerRig rig = await ReplacedChallengerRig.CreateAsync();
		await rig.AddCardAsync("Done");
		await rig.CompleteCardsAsync();
		await rig.Page.StartAsync<AgentTable>();
		rig.Agents.BeforePreview = () => rig.SetChallengerElsewhereAsync(rig.Alice);
		rig.Agents.BeforeWrite = () => rig.Agents.Writes > 20 ? throw new InvalidOperationException("The write is retried without end.") : rig.SetChallengerElsewhereAsync(rig.Bob);

		await ChooseNoneAsync(rig);

		Assert.Equal(2, rig.Agents.Writes);
		await rig.AssertBobKeepsTheRoleAsync();
		Assert.Contains("nothing was changed", Assert.Single(await rig.Page.AlertsAsync()), StringComparison.Ordinal);
	}

	// The browser still shows what it has not acknowledged, so the press arrives after the table moved on to Bob.
	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	public async Task PressesMeantForTheOldChallenger_ThatArriveAfterTheTableShowsAnother_TakeNothingFromThatAgent(int affected)
	{
		await using ReplacedChallengerRig rig = await ReplacedChallengerRig.CreateAsync();
		await rig.AddCardAsync("Shown");
		await rig.Page.StartAsync<AgentTable>();
		await ChooseNoneAsync(rig);
		GateRenderedElement none = await rig.Page.FindRadioAsync(None);
		GateRenderedElement confirm = await rig.Page.FindButtonAsync(Confirm);
		await rig.SetChallengerElsewhereAsync(rig.Bob);
		await rig.ChangeCardsAsync(affected);
		await rig.Page.HoldAcknowledgementsAsync();
		await rig.Page.RaiseComponentEventAsync<AgentEditor, bool>(editor => editor.VisibleChanged, false);
		Assert.Empty(await rig.Page.AlertsAsync());

		await rig.Page.ClickAsync(confirm);
		await rig.Page.ClickAsync(confirm, clicks: 2);
		await rig.Page.SetCheckedAsync(none, true);
		await rig.Page.AcknowledgeAsync();

		await rig.AssertBobKeepsTheRoleAsync();
		Assert.Equal(0, rig.Agents.Writes);
	}

	[Fact]
	public async Task ConfirmingWithADoubleClick_AfterAnotherAgentTookTheRole_TakesNothingFromThatAgent()
	{
		await using ReplacedChallengerRig rig = await ReplacedChallengerRig.CreateAsync();
		await rig.AddCardAsync("Shown");
		await rig.Page.StartAsync<AgentTable>();
		await ChooseNoneAsync(rig);
		GateRenderedElement confirm = await rig.Page.FindButtonAsync(Confirm);
		await rig.SetChallengerElsewhereAsync(rig.Bob);
		await rig.CompleteCardsAsync();
		await rig.Page.HoldAcknowledgementsAsync();

		await rig.Page.ClickAsync(confirm);
		await rig.Page.ClickAsync(confirm, clicks: 2);
		await rig.Page.AcknowledgeAsync();

		await rig.AssertBobKeepsTheRoleAsync();
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task AQuestion_IsWithdrawnForGoodOnceTheTableShowsAnotherChallengerOrNone(bool replaced)
	{
		await using ReplacedChallengerRig rig = await ReplacedChallengerRig.CreateAsync();
		await rig.AddCardAsync("Shown");
		await rig.Page.StartAsync<AgentTable>();
		await ChooseNoneAsync(rig);
		Assert.Single(await rig.Page.AlertsAsync());
		await rig.SetChallengerElsewhereAsync(replaced ? rig.Bob : null);

		await rig.Page.RaiseComponentEventAsync<AgentEditor, bool>(editor => editor.VisibleChanged, false);
		Assert.Empty(await rig.Page.AlertsAsync());

		await rig.SetChallengerElsewhereAsync(rig.Alice);
		await rig.Page.RaiseComponentEventAsync<AgentEditor, bool>(editor => editor.VisibleChanged, false);
		Assert.Empty(await rig.Page.AlertsAsync());
	}

	// The refusal created the rows again, and with them the radio that had the focus.
	private static async Task AssertBobsRadioIsShownAndHasTheFocusAsync(ReplacedChallengerRig rig)
	{
		GateRenderedElement radio = await rig.Page.FindRadioAsync("Bob challenges work before merge");
		Assert.Equal("true", radio.Attribute("checked"));
		Assert.Equal(radio.ReferenceId, Assert.IsType<ElementReference>(rig.Browser.Calls.Last(call => call.Identifier == GateStubJsRuntime.FocusIdentifier).Arguments[0]).Id);
	}

	private static async Task ChooseNoneAsync(ReplacedChallengerRig rig)
	{
		await rig.Page.SetCheckedAsync(await rig.Page.FindRadioAsync(None), true);
	}
}
