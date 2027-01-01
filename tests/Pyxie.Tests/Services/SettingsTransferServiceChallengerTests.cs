using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Instructions;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Transfer;
using Pyxie.Tests.Support;
using Pyxie.Tests.Transfer.Files;

using Xunit;

namespace Pyxie.Tests.Services;

/// <summary>An import follows the rules a person's changes to the challenger follow, and settings that say nothing about challenging change nothing about it.</summary>
public sealed class SettingsTransferServiceChallengerTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	private static ProjectSettings Agents(params AgentInput[] agents)
	{
		return new ProjectSettings(agents, null, null, null);
	}

	private static Task<Agent> AddChallengerAsync(TestDatabase database)
	{
		return TestData.AddAgentAsync(database, "Chuck", canWork: true, canReview: true, canChallenge: true);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ImportAsync_MovesTheRoleBetweenAgentsWithoutChangingACard(bool firstHoldsIt)
	{
		await using TestDatabase database = new();
		Agent first = await TestData.AddAgentAsync(database, "First", canWork: true, canReview: true, canChallenge: firstHoldsIt);
		Agent second = await TestData.AddAgentAsync(database, "Second", canWork: true, canReview: true, canChallenge: !firstHoldsIt);
		WorkCard card = await TestData.AddCardAsync(database, "Card", workerAgentId: first.Id, challenge: CardChallenge.Always);

		ResultAssert.Succeeded(await SettingsTransferServiceTestData.PreviewAndImportAsync(SettingsTransferServiceTestData.Create(database), Agents(AgentInput.From(first) with { CanChallenge = !firstHoldsIt }, AgentInput.From(second) with { CanChallenge = firstHoldsIt }), SettingsTransferServiceTestData.Only(TransferSection.Agents)));

		Assert.Equal(firstHoldsIt ? "Second" : "First", Assert.Single(await SettingsTransferServiceTestData.ReadAgentsAsync(database), agent => agent.CanChallenge).Name);
		await CardAssert.UnchangedAsync(database, card, expectedCardCount: 1);
	}

	[Fact]
	public async Task ImportAsync_ThatLeavesNoChallenger_StopsChallengingCardsThatLeftItToTheChallenger()
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		WorkCard card = await TestData.AddCardAsync(database, "Card", workerAgentId: challenger.Id, challenge: CardChallenge.ChallengersChoice);

		ResultAssert.Succeeded(await SettingsTransferServiceTestData.PreviewAndImportAsync(SettingsTransferServiceTestData.Create(database), Agents(AgentInput.From(challenger) with { CanChallenge = false }), SettingsTransferServiceTestData.Only(TransferSection.Agents)));

		WorkCard? stored = await TestData.FindCardAsync(database, card.Id);
		Assert.Equal((CardChallenge.Never, card.Version + 1), (stored?.Challenge, stored?.Version));
	}

	[Fact]
	public async Task PreviewAndImportAsync_ThatLeavesACardThatMustBeChallengedWithoutAChallenger_AreRefused()
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		WorkCard card = await TestData.AddCardAsync(database, "Card", workerAgentId: challenger.Id, challenge: CardChallenge.Always);
		SettingsTransferService service = SettingsTransferServiceTestData.Create(database);
		ProjectSettings file = Agents(AgentInput.From(challenger) with { CanChallenge = false });

		SettingsImportPreview preview = await SettingsTransferServiceTestData.PreviewAsync(service, file);

		Assert.Contains("Agent 'Chuck' is the challenger", Assert.Single(preview.Sections.Single(section => section.Section == TransferSection.Agents).Problems), StringComparison.Ordinal);
		ResultAssert.Failed(await service.ImportAsync(file, preview, SettingsTransferServiceTestData.Only(TransferSection.Agents), Token));
		Assert.True((await TestData.FindAgentAsync(database, challenger.Id))?.CanChallenge, "A refused import keeps the challenger.");
		await CardAssert.UnchangedAsync(database, card, expectedCardCount: 1);
	}

	[Fact]
	public async Task ImportAsync_OfSettingsThatSayNothingAboutChallenging_KeepsTheChallengerAndItsInstructions()
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		WorkCard card = await TestData.AddCardAsync(database, "Card", workerAgentId: challenger.Id, challenge: CardChallenge.Always);
		InstructionSettingsService instructions = new(database.ContextFactory);
		ResultAssert.Succeeded(await instructions.SaveAsync(SettingsTransferServiceTestData.CustomInstructions, 0, Token));
		ProjectSettings old = new([AgentInput.From(challenger) with { Command = "changed", CanChallenge = false }], null, null, null, new InstructionTemplates("New worker", "New reviewer", InstructionTemplates.Default.Challenger)) { StatesChallenging = false };

		ResultAssert.Succeeded(await SettingsTransferServiceTestData.PreviewAndImportAsync(SettingsTransferServiceTestData.Create(database), old, old.Sections.ToHashSet()));

		Agent? stored = await TestData.FindAgentAsync(database, challenger.Id);
		Assert.Equal(("changed", true), (stored?.Command, stored?.CanChallenge));
		Assert.Equal(new InstructionTemplates("New worker", "New reviewer", SettingsTransferServiceTestData.CustomInstructions.Challenger), (await instructions.GetAsync(Token)).Templates);
		await CardAssert.UnchangedAsync(database, card, expectedCardCount: 1);
	}

	[Fact]
	public async Task PreviewAsync_OfTwoChallengers_NamesThem()
	{
		await using TestDatabase database = new();
		AgentInput one = SettingsTransferServiceTestData.Agent("One") with { CanChallenge = true };

		SettingsImportPreview preview = await SettingsTransferServiceTestData.PreviewAsync(SettingsTransferServiceTestData.Create(database), Agents(one, one with { Name = "Two" }));

		Assert.Contains("Only one agent can challenge cards.", string.Join(" ", preview.Sections.SelectMany(section => section.Problems)), StringComparison.Ordinal);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ImportAsync_GivesTheRoleToANewAgent_WithoutChangingACard(bool holderIsRemoved)
	{
		await using TestDatabase database = new();
		Agent holder = await AddChallengerAsync(database);
		Agent worker = await TestData.AddAgentAsync(database, "Worker", canWork: true, canReview: false);
		await TestData.AddCardAsync(database, "Always", workerAgentId: worker.Id, challenge: CardChallenge.Always);
		await TestData.AddCardAsync(database, "Choice", workerAgentId: worker.Id, challenge: CardChallenge.ChallengersChoice);
		AgentInput newcomer = SettingsTransferServiceTestData.Agent("Newcomer") with { CanChallenge = true };
		AgentInput[] kept = holderIsRemoved ? [] : [AgentInput.From(holder) with { CanChallenge = false }];
		SettingsTransferServiceState before = await SettingsTransferServiceState.ReadAsync(database);

		ResultAssert.Succeeded(await SettingsTransferServiceTestData.PreviewAndImportAsync(SettingsTransferServiceTestData.Create(database), Agents([AgentInput.From(worker), newcomer, .. kept]), SettingsTransferServiceTestData.Only(TransferSection.Agents)));

		Assert.Equal("Newcomer", Assert.Single(await SettingsTransferServiceTestData.ReadAgentsAsync(database), agent => agent.CanChallenge).Name);
		Assert.Equal(before.Cards, (await SettingsTransferServiceState.ReadAsync(database)).Cards);
	}

	[Fact]
	public async Task ImportAsync_ThatGivesTheProjectItsFirstChallenger_LeavesExistingCardsUnchallenged()
	{
		await using TestDatabase database = new();
		Agent agent = await TestData.AddAgentAsync(database, "Chuck", canWork: true, canReview: true);
		WorkCard card = await TestData.AddCardAsync(database, "Card", workerAgentId: agent.Id);

		ResultAssert.Succeeded(await SettingsTransferServiceTestData.PreviewAndImportAsync(SettingsTransferServiceTestData.Create(database), Agents(AgentInput.From(agent) with { CanChallenge = true }), SettingsTransferServiceTestData.Only(TransferSection.Agents)));

		Assert.True((await TestData.FindAgentAsync(database, agent.Id))?.CanChallenge, "The file's challenger is the project's.");
		await CardAssert.UnchangedAsync(database, card, expectedCardCount: 1);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ImportAsync_ThatLosesTheChallenger_ChangesOnlyUnfinishedCardsLeftToItsChoice(bool agentIsRemoved)
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		Agent worker = await TestData.AddAgentAsync(database, "Worker", canWork: true, canReview: false);
		WorkCard queued = await TestData.AddCardAsync(database, "Queued", workerAgentId: worker.Id, challenge: CardChallenge.ChallengersChoice);
		WorkCard running = await TestData.AddCardAsync(database, "Running", CardLane.Challenge, workerAgentId: worker.Id, challenge: CardChallenge.ChallengersChoice);
		WorkCard never = await TestData.AddCardAsync(database, "Never", workerAgentId: worker.Id);
		WorkCard complete = await TestData.AddCardAsync(database, "Complete", CardLane.Complete, workerAgentId: worker.Id, challenge: CardChallenge.ChallengersChoice);
		WorkCard closed = await TestData.AddCardAsync(database, "Closed", CardLane.Closed, workerAgentId: worker.Id, challenge: CardChallenge.Always);
		AgentInput[] kept = agentIsRemoved ? [] : [AgentInput.From(challenger) with { CanChallenge = false }];
		SettingsTransferService service = SettingsTransferServiceTestData.Create(database);
		ProjectSettings file = Agents([AgentInput.From(worker), .. kept]);
		SettingsTransferServiceState before = await SettingsTransferServiceState.ReadAsync(database);
		database.Clock.Tick();

		SettingsImportPreview preview = await SettingsTransferServiceTestData.PreviewAsync(service, file);
		before.AssertUnchanged(await SettingsTransferServiceState.ReadAsync(database));
		ResultAssert.Succeeded(await service.ImportAsync(file, preview, SettingsTransferServiceTestData.Only(TransferSection.Agents), Token));

		foreach (WorkCard card in new[] { queued, running })
		{
			WorkCard? released = await TestData.FindCardAsync(database, card.Id);
			Assert.Equal((CardChallenge.Never, card.Version + 1), (released?.Challenge, released?.Version));
			Assert.True(released?.UpdatedUtc > card.UpdatedUtc, "A card the import changes is stamped with when it did.");
		}

		foreach (WorkCard card in new[] { never, complete, closed })
		{
			WorkCard? left = await TestData.FindCardAsync(database, card.Id);
			Assert.Equal((card.Challenge, card.Version, card.UpdatedUtc), (left?.Challenge, left?.Version, left?.UpdatedUtc));
		}
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ImportAsync_RefusedByACardThatIsAlwaysChallenged_RollsBackTheCardsItReleased(bool everyAgentIsRemoved)
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		await TestData.AddCardAsync(database, "Always", workerAgentId: null, challenge: CardChallenge.Always);
		await TestData.AddCardAsync(database, "Choice", workerAgentId: null, challenge: CardChallenge.ChallengersChoice);
		SettingsTransferService service = SettingsTransferServiceTestData.Create(database);
		ProjectSettings file = everyAgentIsRemoved ? Agents() : Agents(AgentInput.From(challenger) with { CanChallenge = false });
		SettingsTransferServiceState before = await SettingsTransferServiceState.ReadAsync(database);

		SettingsImportPreview preview = await SettingsTransferServiceTestData.PreviewAsync(service, file);
		string error = ResultAssert.Failed(await service.ImportAsync(file, preview, SettingsTransferServiceTestData.Only(TransferSection.Agents), Token));

		string problem = Assert.Single(Assert.Single(preview.Sections).Problems);
		Assert.Equal("Agent 'Chuck' is the challenger, and 1 card that is not complete must always be challenged. Choose another challenger first, or change those cards.", problem);
		Assert.Equal($"Nothing was imported.\n{problem}", error);
		before.AssertUnchanged(await SettingsTransferServiceState.ReadAsync(database));
	}

	[Theory]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(3)]
	[InlineData(4)]
	[InlineData(5)]
	[InlineData(6)]
	public async Task AFileFromBeforeChallengers_PreviewsNoChangeToThemAndKeepsThem(int version)
	{
		await using TestDatabase database = new();
		await TestData.AddAgentAsync(database, "Chuck", canWork: true, canReview: true, command: "claude", canChallenge: true);
		await TestData.AddCardAsync(database, "Always", workerAgentId: null, challenge: CardChallenge.Always);
		await TestData.AddCardAsync(database, "Choice", workerAgentId: null, challenge: CardChallenge.ChallengersChoice);
		InstructionSettingsService instructions = new(database.ContextFactory);
		ResultAssert.Succeeded(await instructions.SaveAsync(new InstructionTemplates("Build it.", "Check it.", "Break it our way."), 0, Token));
		ProjectSettings old = OldFile(version, "Chuck", "claude", "Build it.");
		SettingsTransferService service = SettingsTransferServiceTestData.Create(database);
		SettingsTransferServiceState before = await SettingsTransferServiceState.ReadAsync(database);

		SettingsImportPreview preview = await SettingsTransferServiceTestData.PreviewAsync(service, old);
		ResultAssert.Succeeded(await service.ImportAsync(old, preview, old.Sections.ToHashSet(), Token));

		Assert.All(preview.Sections, section => Assert.True(section.CanImport && !section.Changes.HasChanges, $"A version {version} file that matches everything it can hold changes nothing, but {section.Section} lists {string.Join(", ", section.Changes.Changed.Concat(section.Problems))}."));
		before.AssertUnchanged(await SettingsTransferServiceState.ReadAsync(database));

		ProjectSettings changed = OldFile(version, "Chuck", "claude-next", "Build it well.");
		SettingsImportPreview changing = await SettingsTransferServiceTestData.PreviewAsync(service, changed);
		ResultAssert.Succeeded(await service.ImportAsync(changed, changing, changed.Sections.ToHashSet(), Token));

		Assert.Equal(["Chuck"], changing.Find(TransferSection.Agents)?.Changes.Changed);
		Agent stored = Assert.Single(await SettingsTransferServiceTestData.ReadAgentsAsync(database));
		Assert.Equal(("claude-next", true), (stored.Command, stored.CanChallenge));
		Assert.Equal(before.Cards, (await SettingsTransferServiceState.ReadAsync(database)).Cards);
		if (version >= 4)
		{
			Assert.Equal(["Worker briefing"], changing.Find(TransferSection.Instructions)?.Changes.Changed);
		}

		Assert.Equal(new InstructionTemplates(version >= 4 ? "Build it well." : "Build it.", "Check it.", "Break it our way."), (await instructions.GetAsync(Token)).Templates);
	}

	[Theory]
	[InlineData(CardChallenge.ChallengersChoice)]
	[InlineData(CardChallenge.Always)]
	public async Task AFileFromBeforeChallengersThatDoesNotHoldTheChallenger_FollowsTheRulesOfItsRemoval(CardChallenge challenge)
	{
		await using TestDatabase database = new();
		await AddChallengerAsync(database);
		WorkCard card = await TestData.AddCardAsync(database, "Card", workerAgentId: null, challenge: challenge);
		SettingsTransferService service = SettingsTransferServiceTestData.Create(database);
		ProjectSettings old = OldFile(6, "Someone else", "claude", "Build it.");

		SettingsImportPreview preview = await SettingsTransferServiceTestData.PreviewAsync(service, old);
		bool imported = (await service.ImportAsync(old, preview, SettingsTransferServiceTestData.Only(TransferSection.Agents), Token)).Succeeded;

		SectionPreview? agents = preview.Find(TransferSection.Agents);
		Assert.Equal(["Chuck"], agents?.Changes.Removed);
		Assert.Equal(challenge == CardChallenge.ChallengersChoice, imported);
		Assert.Equal(imported, agents?.CanImport);
		Assert.Equal(imported ? CardChallenge.Never : CardChallenge.Always, (await TestData.FindCardAsync(database, card.Id))?.Challenge);
	}

	// The file changes both agents before and after, so the names the preview lists stay the same and only the section's revision can tell that the role moved.
	[Theory]
	[InlineData("given")]
	[InlineData("moved")]
	[InlineData("cleared")]
	public async Task ImportAsync_AfterTheChallengerChangedSinceThePreview_IsRefusedAsStale(string change)
	{
		await using TestDatabase database = new();
		Agent first = await TestData.AddAgentAsync(database, "First", canWork: true, canReview: true, canChallenge: change != "given");
		Agent second = await TestData.AddAgentAsync(database, "Second", canWork: true, canReview: true);
		SettingsTransferService service = SettingsTransferServiceTestData.Create(database);
		ProjectSettings file = Agents(AgentInput.From(first) with { Command = "next" }, AgentInput.From(second) with { Command = "next" });
		SettingsImportPreview preview = await SettingsTransferServiceTestData.PreviewAsync(service, file);
		await new AgentService(database.ContextFactory, database.Clock).ReplaceChallengerAsync(change switch { "given" => first.Id, "moved" => second.Id, _ => null });
		SettingsTransferServiceState before = await SettingsTransferServiceState.ReadAsync(database);

		Assert.Contains("changed after the preview", ResultAssert.Failed(await service.ImportAsync(file, preview, SettingsTransferServiceTestData.Only(TransferSection.Agents), Token)), StringComparison.Ordinal);
		before.AssertUnchanged(await SettingsTransferServiceState.ReadAsync(database));
	}

	[Theory]
	[InlineData(TransferSection.Agents)]
	[InlineData(TransferSection.Instructions)]
	public async Task ImportAsync_OfAFileThatSaysSomethingAboutChallenging_IsRefusedAfterAPreviewOfOneThatDoesNot(TransferSection section)
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		ResultAssert.Succeeded(await new InstructionSettingsService(database.ContextFactory).SaveAsync(SettingsTransferServiceTestData.CustomInstructions, 0, Token));
		SettingsTransferService service = SettingsTransferServiceTestData.Create(database);
		ProjectSettings stating = new([AgentInput.From(challenger) with { Command = "next", CanChallenge = false }], null, null, null, InstructionTemplates.Default);
		SettingsImportPreview preview = await SettingsTransferServiceTestData.PreviewAsync(service, stating with { StatesChallenging = false });
		SettingsTransferServiceState before = await SettingsTransferServiceState.ReadAsync(database);

		Assert.Contains("changed after the preview", ResultAssert.Failed(await service.ImportAsync(stating, preview, SettingsTransferServiceTestData.Only(section), Token)), StringComparison.Ordinal);
		before.AssertUnchanged(await SettingsTransferServiceState.ReadAsync(database));
	}

	[Fact]
	public async Task ImportAsync_AfterOnlyTheChallengerBriefingChangedSinceThePreview_IsRefusedAsStale()
	{
		await using TestDatabase database = new();
		InstructionSettingsService instructions = new(database.ContextFactory);
		SettingsTransferService service = SettingsTransferServiceTestData.Create(database);
		ProjectSettings old = OldFile(6, "Chuck", "claude", "Build it.");
		SettingsImportPreview preview = await SettingsTransferServiceTestData.PreviewAsync(service, old);
		InstructionSettings saved = ResultAssert.Succeeded(await instructions.SaveAsync(InstructionTemplates.Default with { Challenger = "Break it our way." }, 0, Token));

		Assert.Contains("changed after the preview", ResultAssert.Failed(await service.ImportAsync(old, preview, SettingsTransferServiceTestData.Only(TransferSection.Instructions), Token)), StringComparison.Ordinal);
		Assert.Equal(saved, await instructions.GetAsync(Token));
	}

	[Fact]
	public async Task ImportAsync_AfterACardWasSetToAlwaysSinceThePreview_IsRefusedInTheAgentEditorsWords()
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		SettingsTransferService service = SettingsTransferServiceTestData.Create(database);
		ProjectSettings file = Agents(AgentInput.From(challenger) with { CanChallenge = false });
		SettingsImportPreview preview = await SettingsTransferServiceTestData.PreviewAsync(service, file);
		await TestData.AddCardAsync(database, "Late", workerAgentId: challenger.Id, challenge: CardChallenge.Always);
		SettingsTransferServiceState before = await SettingsTransferServiceState.ReadAsync(database);

		Assert.Contains("Agent 'Chuck' is the challenger", ResultAssert.Failed(await service.ImportAsync(file, preview, SettingsTransferServiceTestData.Only(TransferSection.Agents), Token)), StringComparison.Ordinal);
		before.AssertUnchanged(await SettingsTransferServiceState.ReadAsync(database));
	}

	// The notice counts cards, so only the revision tells these cards from as many others, and a card that arrived from none at all.
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ImportAsync_ThatWouldStopChallengingOtherCardsThanThePreviewShowed_IsRefusedAsStale(bool anyShown)
	{
		await using TestDatabase database = new();
		Agent challenger = await AddChallengerAsync(database);
		SettingsTransferService service = SettingsTransferServiceTestData.Create(database);
		ProjectSettings file = Agents(AgentInput.From(challenger) with { CanChallenge = false });
		WorkCard? shown = anyShown ? await TestData.AddCardAsync(database, "Shown", workerAgentId: challenger.Id, challenge: CardChallenge.ChallengersChoice) : null;
		SettingsImportPreview preview = await SettingsTransferServiceTestData.PreviewAsync(service, file);
		if (shown is not null)
		{
			ResultAssert.Succeeded(await new CardService(database.ContextFactory, database.Clock).DeleteAsync(shown.Id, Token));
		}

		await TestData.AddCardAsync(database, "Other", workerAgentId: challenger.Id, challenge: CardChallenge.ChallengersChoice);
		SettingsTransferServiceState before = await SettingsTransferServiceState.ReadAsync(database);
		SettingsImportPreview now = await SettingsTransferServiceTestData.PreviewAsync(service, file);
		Assert.Equal(anyShown, preview.Find(TransferSection.Agents)?.Notice == now.Find(TransferSection.Agents)?.Notice);

		Assert.Contains("changed after the preview", ResultAssert.Failed(await service.ImportAsync(file, preview, SettingsTransferServiceTestData.Only(TransferSection.Agents), Token)), StringComparison.Ordinal);
		before.AssertUnchanged(await SettingsTransferServiceState.ReadAsync(database));
		ResultAssert.Succeeded(await service.ImportAsync(file, now, SettingsTransferServiceTestData.Only(TransferSection.Agents), Token));
	}

	// A real file of an older version, holding an agent and, from version 4, the two briefings it knew.
	private static ProjectSettings OldFile(int version, string agent, string command, string worker)
	{
		string authentication = version >= 3 ? "\"authentication\":\"account\"," : string.Empty;
		string launch = version == 4 ? ",\"workerLaunch\":\"Go.\",\"reviewerLaunch\":\"Go.\"" : string.Empty;
		string instructions = version >= 4 ? $",\"instructions\":{{\"worker\":\"{worker}\",\"reviewer\":\"Check it.\"{launch}}}" : string.Empty;

		return ResultAssert.Succeeded(SettingsFileText.Read($$"""{"format":"pyxie.project-settings","version":{{version}},"agents":[{{{authentication}}"name":"{{agent}}","harness":"claudeCode","command":"{{command}}","arguments":"","canWork":true,"canReview":true,"canMerge":false}]{{instructions}}}"""));
	}
}
