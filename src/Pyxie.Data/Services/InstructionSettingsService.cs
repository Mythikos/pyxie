using Microsoft.EntityFrameworkCore;

using Pyxie.Data.Entities;
using Pyxie.Data.Instructions;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Internal;
using Pyxie.Data.Services.Results;

namespace Pyxie.Data.Services;

/// <summary>Persists instruction edits with a compare-and-swap against the displayed version.</summary>
/// <param name="contextFactory">The open project's context factory.</param>
public sealed class InstructionSettingsService(IDbContextFactory<ProjectDbContext> contextFactory) : IInstructionSettingsService
{
	/// <inheritdoc/>
	public async Task<InstructionSettings> GetAsync(CancellationToken cancellationToken)
	{
		await using ProjectDbContext context = await contextFactory.CreateDbContextAsync(cancellationToken);
		return await InstructionSettingsStore.ReadAsync(context, cancellationToken);
	}

	/// <inheritdoc/>
	public async Task<ServiceResult<InstructionSettings>> SaveAsync(InstructionTemplates templates, int expectedVersion, CancellationToken cancellationToken)
	{
		if (InstructionSettingsInputRules.Check(templates).FirstOrDefault() is string error)
		{
			return ServiceResult<InstructionSettings>.Failure(error);
		}

		await using ProjectDbContext context = await contextFactory.CreateDbContextAsync(cancellationToken);
		return await InstructionSettingsStore.WriteAsync(context, templates, expectedVersion, cancellationToken)
			? ServiceResult<InstructionSettings>.Success(new InstructionSettings(templates, expectedVersion + 1))
			: ServiceResult<InstructionSettings>.Failure("The instructions changed elsewhere. Reload them, then save again.");
	}
}
