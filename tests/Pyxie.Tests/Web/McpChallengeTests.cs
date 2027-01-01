using System.Text.Json;

using ModelContextProtocol;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Projects;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Runtime.Orchestration;
using Pyxie.Tests.Support;
using Pyxie.Web.Mcp;

using Xunit;

namespace Pyxie.Tests.Web;

/// <summary>An external agent chooses the challenger and what each card asks of it under the same rules as a person, and an edit that leaves a role or the challenge out never takes it away.</summary>
public sealed class McpChallengeTests
{
	private const int ProjectId = 1;

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	private static PipelineController Open()
	{
		OpenProject open = new();
		open.Set(new Project { Id = ProjectId, Name = "Challenge" });
		return new PipelineController(open);
	}

	private static CardTools CardToolsOf(PipelineRig rig) => new(Open(), new PipelineActivity(), rig.Cards);

	private static ProjectSettingsTools SettingsToolsOf(PipelineRig rig)
	{
		return new(Open(), new PipelineActivity(), rig.Agents, new CategoryService(rig.Database.ContextFactory), new GateService(rig.Database.ContextFactory), new SandboxSettingsService(rig.Database.ContextFactory, rig.Database.Clock), new InstructionSettingsService(rig.Database.ContextFactory));
	}

	private static async Task<Agent> FindAsync(PipelineRig rig, int agentId) => Assert.Single(await rig.Agents.ListAsync(Token), agent => agent.Id == agentId);

	private static async Task<CardChallenge> ChallengeOfAsync(PipelineRig rig, int cardId) => ResultAssert.Succeeded(await rig.Cards.GetAsync(cardId, Token)).Challenge;

	private static Task<object> SaveAsync(ProjectSettingsTools tools, Agent agent, string name, bool? canMerge = null, bool? canChallenge = null)
	{
		return tools.SaveAgentAsync(ProjectId, name, agent.Harness, agent.Authentication, agent.CanWork, agent.CanReview, Token, agent.Id, agent.Command, agent.Arguments, canMerge, canChallenge, SettingsRevision.Of(agent));
	}

	private static Task<object> UpdateAsync(CardTools tools, WorkCard card, string name, CardChallenge? challenge = null)
	{
		return tools.UpdateCardAsync(ProjectId, card.Id, card.Version, name, card.Description, card.CategoryId, card.WorkerAgentId.GetValueOrDefault(), card.ReviewerAgentId, card.AttemptLimit, Token, challenge);
	}

	[Fact]
	public async Task SaveAgent_KeepsTheRolesItIsNotToldAbout()
	{
		await using PipelineRig rig = new();
		ProjectSettingsTools tools = SettingsToolsOf(rig);
		Agent agent = await TestData.AddAgentAsync(rig.Database, "Both", canWork: true, canReview: true);
		await tools.SetMergeAgentAsync(ProjectId, agent.Id, Token);
		await tools.SetChallengerAsync(ProjectId, agent.Id, Token);
		WorkCard choice = await TestData.AddCardAsync(rig.Database, "Choice", challenge: CardChallenge.ChallengersChoice);

		JsonElement renamed = JsonSerializer.SerializeToElement(await SaveAsync(tools, await FindAsync(rig, agent.Id), "Renamed"));

		Assert.True(renamed.GetProperty("CanMerge").GetBoolean(), "The merge role was left out, so it stays.");
		Assert.True(renamed.GetProperty("CanChallenge").GetBoolean(), "The challenger role was left out, so it stays.");
		Assert.Equal(CardChallenge.ChallengersChoice, await ChallengeOfAsync(rig, choice.Id));

		await SaveAsync(tools, await FindAsync(rig, agent.Id), "Renamed", canMerge: false);
		Agent challenger = await FindAsync(rig, agent.Id);
		Assert.Equal((false, true), (challenger.CanMerge, challenger.CanChallenge));

		await SaveAsync(tools, challenger, "Renamed", canChallenge: false);
		Assert.False((await FindAsync(rig, agent.Id)).CanChallenge, "A role that is turned off is taken away.");
		Assert.Equal(CardChallenge.Never, await ChallengeOfAsync(rig, choice.Id));
	}

	[Fact]
	public async Task SaveAgent_GivesANewAgentOnlyTheRolesItIsToldAbout()
	{
		await using PipelineRig rig = new();
		ProjectSettingsTools tools = SettingsToolsOf(rig);

		JsonElement plain = JsonSerializer.SerializeToElement(await tools.SaveAgentAsync(ProjectId, "Plain", HarnessKind.Codex, AgentAuthentication.Account, true, true, Token));
		JsonElement challenger = JsonSerializer.SerializeToElement(await tools.SaveAgentAsync(ProjectId, "Challenger", HarnessKind.Codex, AgentAuthentication.Account, false, false, Token, canChallenge: true));

		Assert.Equal((false, false), (plain.GetProperty("CanMerge").GetBoolean(), plain.GetProperty("CanChallenge").GetBoolean()));
		Assert.Equal((false, true), (challenger.GetProperty("CanMerge").GetBoolean(), challenger.GetProperty("CanChallenge").GetBoolean()));
	}

	[Fact]
	public async Task SetChallenger_FollowsTheRulesForLosingTheChallenger()
	{
		await using PipelineRig rig = new();
		ProjectSettingsTools tools = SettingsToolsOf(rig);
		Agent agent = await TestData.AddAgentAsync(rig.Database, "Chuck", canWork: true, canReview: true);
		await tools.SetChallengerAsync(ProjectId, agent.Id, Token);
		WorkCard always = await TestData.AddCardAsync(rig.Database, "Always", challenge: CardChallenge.Always);

		McpException refusal = await Assert.ThrowsAsync<McpException>(() => tools.SetChallengerAsync(ProjectId, null, Token));
		Assert.Contains("must always be challenged", refusal.Message, StringComparison.Ordinal);
		Assert.True((await FindAsync(rig, agent.Id)).CanChallenge, "A refused change keeps the challenger.");

		await UpdateAsync(CardToolsOf(rig), always, "Always", CardChallenge.ChallengersChoice);
		await tools.SetChallengerAsync(ProjectId, null, Token);
		Assert.False((await FindAsync(rig, agent.Id)).CanChallenge, "Null clears the role.");
		Assert.Equal(CardChallenge.Never, await ChallengeOfAsync(rig, always.Id));
	}

	[Fact]
	public async Task CreateAndUpdateCard_DefaultTheChallengeOnceAndThenKeepIt()
	{
		await using PipelineRig rig = new();
		CardTools tools = CardToolsOf(rig);
		WorkCard existing = await rig.CreateCardAsync("Existing");

		async Task<JsonElement> CreateAsync(string name, CardChallenge? challenge = null)
		{
			return JsonSerializer.SerializeToElement(await tools.CreateCardAsync(ProjectId, name, "Do it.", existing.CategoryId, existing.WorkerAgentId.GetValueOrDefault(), Token, challenge: challenge));
		}

		Assert.Equal((int)CardChallenge.Never, (await CreateAsync("Before")).GetProperty("Challenge").GetInt32());
		await Assert.ThrowsAsync<McpException>(() => CreateAsync("Refused", CardChallenge.Always));

		await rig.AddChallengerAsync();
		Assert.Equal((int)CardChallenge.ChallengersChoice, (await CreateAsync("After")).GetProperty("Challenge").GetInt32());
		int alwaysId = (await CreateAsync("Always", CardChallenge.Always)).GetProperty("Id").GetInt32();
		Assert.Equal(CardChallenge.Never, await ChallengeOfAsync(rig, existing.Id));

		await UpdateAsync(tools, ResultAssert.Succeeded(await rig.Cards.GetAsync(alwaysId, Token)), "Renamed");
		Assert.Equal(CardChallenge.Always, await ChallengeOfAsync(rig, alwaysId));
		await UpdateAsync(tools, ResultAssert.Succeeded(await rig.Cards.GetAsync(alwaysId, Token)), "Renamed", CardChallenge.Never);
		Assert.Equal(CardChallenge.Never, await ChallengeOfAsync(rig, alwaysId));
	}
}
