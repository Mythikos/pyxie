using Microsoft.EntityFrameworkCore;

using Pyxie.Data.Entities;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Internal;

namespace Pyxie.Data.Transfer.Planning;

/// <summary>A project's settings as stored, read untracked: what an export writes and what an import is planned against.</summary>
/// <param name="Agents">The agents in the order they were made.</param>
/// <param name="Gates">The gates in the order they run.</param>
/// <param name="Categories">The categories in the order they were made.</param>
/// <param name="Sandbox">The stored sandbox settings, or <see langword="null"/> while none were saved.</param>
/// <param name="Instructions">The effective instructions and their stored revision.</param>
internal sealed record SettingsSnapshot(IReadOnlyList<Agent> Agents, IReadOnlyList<Gate> Gates, IReadOnlyList<Category> Categories, SandboxSettings? Sandbox, InstructionSettings Instructions)
{
	/// <summary>Reads a project's settings.</summary>
	/// <param name="context">The context.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The settings as stored.</returns>
	public static async Task<SettingsSnapshot> ReadAsync(ProjectDbContext context, CancellationToken cancellationToken)
	{
		List<Agent> agents = await context.Agents.AsNoTracking().OrderBy(agent => agent.Id).ToListAsync(cancellationToken);
		List<Gate> gates = await context.Gates.AsNoTracking().OrderBy(gate => gate.SortOrder).ThenBy(gate => gate.Id).ToListAsync(cancellationToken);
		List<Category> categories = await context.Categories.AsNoTracking().OrderBy(category => category.Id).ToListAsync(cancellationToken);
		SandboxSettings? sandbox = await SandboxSettingsStore.FindAsync(context, cancellationToken);
		InstructionSettings instructions = await InstructionSettingsStore.ReadAsync(context, cancellationToken);

		return new SettingsSnapshot(agents, gates, categories, sandbox, instructions);
	}

	/// <summary>Identifies both sides of the reviewed change in one section, including stored row identities, incoming values in file order, and whether the file says anything about challenging.</summary>
	/// <param name="section">The section being reviewed.</param>
	/// <param name="incoming">The normalized settings the import would apply.</param>
	public string RevisionOf(TransferSection section, ProjectSettings incoming) => section switch
	{
		TransferSection.Agents => SettingsRevision.Hash(new { Stored = Agents, Incoming = incoming.Agents, incoming.StatesChallenging }),
		TransferSection.Gates => SettingsRevision.Hash(new { Stored = Gates, Incoming = incoming.Gates }),
		TransferSection.Categories => SettingsRevision.Hash(new { Stored = Categories, Incoming = incoming.Categories }),
		TransferSection.Sandbox => SettingsRevision.Hash(new { Stored = SandboxSettingsStore.EffectiveDockerfile(Sandbox), Incoming = incoming.Sandbox }),
		TransferSection.Instructions => SettingsRevision.Hash(new { Stored = Instructions, Incoming = incoming.Instructions, incoming.StatesChallenging }),
		_ => throw new ArgumentOutOfRangeException(nameof(section)),
	};

	/// <summary>Gets the settings as a settings file holds them: every section, agents and categories by name as the editors list them, gates in the order they run, and the Dockerfile in effect.</summary>
	/// <returns>The settings.</returns>
	public ProjectSettings ToSettings()
	{
		return new ProjectSettings(
			[.. Agents.OrderBy(agent => agent.Name, StringComparer.Ordinal).ThenBy(agent => agent.Id).Select(AgentInput.From)],
			[.. Gates.Select(GateInput.From)],
			[.. Categories.OrderBy(category => category.Name, StringComparer.Ordinal).ThenBy(category => category.Id).Select(CategoryInput.From)],
			new SandboxSettingsInput(SandboxSettingsStore.EffectiveDockerfile(Sandbox)),
			Instructions.Templates);
	}
}
