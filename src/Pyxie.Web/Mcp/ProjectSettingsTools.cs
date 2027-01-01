using System.ComponentModel;

using ModelContextProtocol;
using ModelContextProtocol.Server;

using Pyxie.Data.Colors;
using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Instructions;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Transfer;
using Pyxie.Runtime.Orchestration;
using Pyxie.Runtime.Projects;
using Pyxie.Web.Components.Settings.Models;

namespace Pyxie.Web.Mcp;

internal sealed class ProjectSettingsTools(PipelineController pipeline, PipelineActivity activity, IAgentService agents, ICategoryService categories, IGateService gates, ISandboxSettingsService sandbox, IInstructionSettingsService instructions)
{
	[McpServerTool(ReadOnly = true), Description("Read agents, categories, ordered gates and the sandbox Dockerfile with their IDs and revisions. Use get_project_instructions for the worker, reviewer and challenger templates.")]
	public async Task<object> GetProjectSettingsAsync(int projectId, CancellationToken cancellationToken)
	{
		using ProjectLease lease = pipeline.AcquireProject(projectId).Value();
		return new { Agents = (await agents.ListAsync(cancellationToken)).Select(Describe).ToArray(), Categories = (await categories.ListAsync(cancellationToken)).Select(Describe).ToArray(), Gates = (await gates.ListAsync(cancellationToken)).Select(Describe).ToArray(), Sandbox = await sandbox.GetAsync(cancellationToken) };
	}

	[McpServerTool(ReadOnly = true), Description("Read the project's worker, reviewer and challenger Markdown briefing templates and their version for editing.")]
	public async Task<object> GetProjectInstructionsAsync(int projectId, CancellationToken cancellationToken)
	{
		using ProjectLease lease = pipeline.AcquireProject(projectId).Value();
		return await instructions.GetAsync(cancellationToken);
	}

	[McpServerTool, Description("Save the project's worker, reviewer and challenger Markdown briefing templates together; none may be blank. Supply the version from get_project_instructions. Applies to rounds opened after saving.")]
	public async Task<object> SaveProjectInstructionsAsync(int projectId, InstructionTemplates templates, int expectedVersion, CancellationToken cancellationToken)
	{
		using ProjectLease lease = pipeline.AcquireProject(projectId).Value();
		InstructionSettings saved = (await instructions.SaveAsync(templates, expectedVersion, cancellationToken)).Value();
		if (saved.Version != expectedVersion)
		{
			activity.NotifySettingsChanged(projectId, TransferSection.Instructions);
		}

		return saved;
	}

	[McpServerTool, Description("Create an agent or replace the definition by supplying agentId and its expectedRevision from get_project_settings. Choose DeepSeek and ApiKey to use the machine's DeepSeek API key, or Antigravity and ApiKey to use its Gemini API key. Omitted command and arguments use the harness defaults. canMerge and canChallenge make the agent the project's merge agent or challenger, which only one agent can be; omitted, an edited agent keeps the role it has and a new agent does not get it. Setting canChallenge to false on the challenger follows the rules of set_challenger for clearing the role: unfinished cards on ChallengersChoice then become Never, and it is refused while an unfinished card is on Always. Use get_harness_setup for credential instructions.")]
	public async Task<object> SaveAgentAsync(int projectId, string name, HarnessKind harness, AgentAuthentication authentication, bool canWork, bool canReview, CancellationToken cancellationToken, int? agentId = null, string? command = null, string? arguments = null, bool? canMerge = null, bool? canChallenge = null, string? expectedRevision = null)
	{
		using ProjectLease lease = pipeline.AcquireProject(projectId).Value();

		// The roles the caller left out come from the agent as it is now; the revision check refuses the edit when it changed since the caller read it.
		Agent? stored = agentId.HasValue ? (await agents.ListAsync(cancellationToken)).FirstOrDefault(existing => existing.Id == agentId.Value) : null;
		AgentInput input = new(name, harness, command ?? HarnessInfo.DefaultCommand(harness), arguments ?? HarnessInfo.DefaultArguments(harness), canWork, canReview, canMerge ?? stored?.CanMerge ?? false, canChallenge ?? stored?.CanChallenge ?? false) { Authentication = authentication };
		Agent agent = (agentId.HasValue ? await agents.UpdateIfCurrentAsync(agentId.Value, input, RevisionForEdit(expectedRevision), canChallenge == false ? ChallengerRemovalConsent.Unconditional : ChallengerRemovalConsent.NotConfirmed, cancellationToken) : await agents.CreateAsync(input, cancellationToken)).Value();
		activity.NotifySettingsChanged(projectId, TransferSection.Agents);
		return Describe(agent);
	}

	[McpServerTool, Description("Assign the project's merge agent in one change. Use null to clear the role.")]
	public async Task<string> SetMergeAgentAsync(int projectId, int? agentId, CancellationToken cancellationToken)
	{
		using ProjectLease lease = pipeline.AcquireProject(projectId).Value();
		string result = (await agents.SetMergeAgentAsync(agentId, cancellationToken)).Done();
		activity.NotifySettingsChanged(projectId, TransferSection.Agents);
		return result;
	}

	[McpServerTool, Description("Assign the project's challenger, the agent that tries to break approved work before Pyxie merges it, in one change. Choosing or replacing it changes no card. Use null for agentId to clear the role: unfinished cards on ChallengersChoice then become Never, and it is refused while an unfinished card is on Always. When the project has a challenger, supply the ID of the agent with canChallenge from get_project_settings as expectedChallengerId; when another agent is the challenger by now, nothing changes and the error names it.")]
	public async Task<string> SetChallengerAsync(int projectId, int? agentId, CancellationToken cancellationToken, int? expectedChallengerId = null)
	{
		using ProjectLease lease = pipeline.AcquireProject(projectId).Value();
		string result = (await agents.SetChallengerAsync(agentId, expectedChallengerId, ChallengerRemovalConsent.Unconditional, cancellationToken)).Done();
		activity.NotifySettingsChanged(projectId, TransferSection.Agents);
		return result;
	}

	[McpServerTool(Destructive = true), Description("Delete an agent under the same assignment rules as Settings. Deleting the challenger sets unfinished cards on ChallengersChoice to Never, and is refused while an unfinished card is on Always.")]
	public async Task<string> DeleteAgentAsync(int projectId, int agentId, string expectedRevision, CancellationToken cancellationToken)
	{
		using ProjectLease lease = pipeline.AcquireProject(projectId).Value();
		string result = (await agents.DeleteIfCurrentAsync(agentId, RevisionForEdit(expectedRevision), ChallengerRemovalConsent.Unconditional, cancellationToken)).Done();
		activity.NotifySettingsChanged(projectId, TransferSection.Agents);
		return result;
	}

	[McpServerTool, Description("Create a gate or replace the fields of gateId using its expectedRevision from get_project_settings. A new gate runs last. Commands run in the project sandbox.")]
	public async Task<object> SaveGateAsync(int projectId, GateInput gate, CancellationToken cancellationToken, int? gateId = null, string? expectedRevision = null)
	{
		using ProjectLease lease = pipeline.AcquireProject(projectId).Value();
		Gate saved = (gateId.HasValue ? await gates.UpdateIfCurrentAsync(gateId.Value, gate, RevisionForEdit(expectedRevision), cancellationToken) : await gates.CreateAsync(gate, cancellationToken)).Value();
		activity.NotifySettingsChanged(projectId, TransferSection.Gates);
		return Describe(saved);
	}

	[McpServerTool, Description("Move a gate to a zero-based position in the execution order. Supply the ordered gate IDs from get_project_settings in expectedOrder.")]
	public async Task<string> MoveGateAsync(int projectId, int gateId, int position, int[] expectedOrder, CancellationToken cancellationToken)
	{
		using ProjectLease lease = pipeline.AcquireProject(projectId).Value();
		string result = (await gates.MoveIfOrderMatchesAsync(gateId, position, expectedOrder ?? throw new McpException("Supply the ordered gate IDs from get_project_settings."), cancellationToken)).Done();
		activity.NotifySettingsChanged(projectId, TransferSection.Gates);
		return result;
	}

	[McpServerTool(Destructive = true), Description("Delete a gate from the project.")]
	public async Task<string> DeleteGateAsync(int projectId, int gateId, string expectedRevision, CancellationToken cancellationToken)
	{
		using ProjectLease lease = pipeline.AcquireProject(projectId).Value();
		string result = (await gates.DeleteIfCurrentAsync(gateId, RevisionForEdit(expectedRevision), cancellationToken)).Done();
		activity.NotifySettingsChanged(projectId, TransferSection.Gates);
		return result;
	}

	[McpServerTool, Description("Create a category with a #RRGGBB chip color.")]
	public async Task<object> CreateCategoryAsync(int projectId, string name, string color, CancellationToken cancellationToken)
	{
		using ProjectLease lease = pipeline.AcquireProject(projectId).Value();
		Category category = (await categories.CreateAsync(name, ParseColor(color), cancellationToken)).Value();
		activity.NotifySettingsChanged(projectId, TransferSection.Categories);
		return Describe(category);
	}

	[McpServerTool, Description("Rename a category in place, retaining its card assignments.")]
	public async Task<object> RenameCategoryAsync(int projectId, int categoryId, string name, string expectedRevision, CancellationToken cancellationToken)
	{
		using ProjectLease lease = pipeline.AcquireProject(projectId).Value();
		Category category = (await categories.UpdateIfCurrentAsync(categoryId, name, null, RevisionForEdit(expectedRevision), cancellationToken)).Value();
		activity.NotifySettingsChanged(projectId, TransferSection.Categories);
		return Describe(category);
	}

	[McpServerTool, Description("Change a category's chip color to #RRGGBB.")]
	public async Task<object> SetCategoryColorAsync(int projectId, int categoryId, string color, string expectedRevision, CancellationToken cancellationToken)
	{
		using ProjectLease lease = pipeline.AcquireProject(projectId).Value();
		Category category = (await categories.UpdateIfCurrentAsync(categoryId, null, ParseColor(color), RevisionForEdit(expectedRevision), cancellationToken)).Value();
		activity.NotifySettingsChanged(projectId, TransferSection.Categories);
		return Describe(category);
	}

	[McpServerTool(Destructive = true), Description("Delete an unused category.")]
	public async Task<string> DeleteCategoryAsync(int projectId, int categoryId, string expectedRevision, CancellationToken cancellationToken)
	{
		using ProjectLease lease = pipeline.AcquireProject(projectId).Value();
		string result = (await categories.DeleteIfCurrentAsync(categoryId, RevisionForEdit(expectedRevision), cancellationToken)).Done();
		activity.NotifySettingsChanged(projectId, TransferSection.Categories);
		return result;
	}

	private static string RevisionForEdit(string? revision) => !string.IsNullOrWhiteSpace(revision) ? revision : throw new McpException("Supply the item's revision from get_project_settings as expectedRevision.");

	private static HexColor ParseColor(string color) => HexColor.TryParse(color, out HexColor parsed) ? parsed : throw new McpException("Use a color in #RRGGBB format.");

	private static object Describe(Agent agent) => new { agent.Id, agent.Name, agent.Harness, agent.Authentication, agent.Command, agent.Arguments, agent.CanWork, agent.CanReview, agent.CanMerge, agent.CanChallenge, Revision = SettingsRevision.Of(agent) };

	private static object Describe(Gate gate) => new { gate.Id, gate.Name, gate.Command, gate.Arguments, gate.TimeoutMinutes, gate.IsEnabled, gate.SortOrder, Revision = SettingsRevision.Of(gate) };

	private static object Describe(Category category) => new { category.Id, category.Name, Color = category.Color.ToString(), Revision = SettingsRevision.Of(category) };
}
