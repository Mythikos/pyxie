using Microsoft.EntityFrameworkCore;

using Pyxie.Data.Entities;
using Pyxie.Data.Instructions;
using Pyxie.Data.Persistence;

namespace Pyxie.Data.Services.Internal;

/// <summary>Reads and conditionally replaces instructions using the caller's project context and transaction.</summary>
internal static class InstructionSettingsStore
{
	public static async Task<InstructionSettings> ReadAsync(ProjectDbContext context, CancellationToken cancellationToken)
	{
		ProjectInstructions stored = await context.Instructions.AsNoTracking().SingleAsync(settings => settings.Id == ProjectInstructions.SingletonId, cancellationToken);
		return stored.Effective();
	}

	public static async Task<bool> WriteAsync(ProjectDbContext context, InstructionTemplates templates, int expectedVersion, CancellationToken cancellationToken)
	{
		int changed = await context.Instructions.Where(settings => settings.Id == ProjectInstructions.SingletonId && settings.Version == expectedVersion)
			.ExecuteUpdateAsync(setters => setters.SetProperty(settings => settings.Worker, templates.Worker).SetProperty(settings => settings.Reviewer, templates.Reviewer).SetProperty(settings => settings.Challenger, templates.Challenger).SetProperty(settings => settings.Version, settings => settings.Version + 1), cancellationToken);

		return changed == 1;
	}
}
