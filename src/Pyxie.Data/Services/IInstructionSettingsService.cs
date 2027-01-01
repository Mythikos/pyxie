using Pyxie.Data.Entities;
using Pyxie.Data.Instructions;
using Pyxie.Data.Services.Results;

namespace Pyxie.Data.Services;

/// <summary>Reads and replaces the open project's worker, reviewer, and challenger instructions.</summary>
public interface IInstructionSettingsService
{
	/// <summary>Reads the instructions in effect for newly opened rounds.</summary>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The effective templates and current revision.</returns>
	Task<InstructionSettings> GetAsync(CancellationToken cancellationToken);

	/// <summary>Replaces every role's instructions together while the project still has the version read.</summary>
	/// <param name="templates">The authored briefings.</param>
	/// <param name="expectedVersion">The revision from the editor's read.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The new revision, or a validation or concurrency error.</returns>
	Task<ServiceResult<InstructionSettings>> SaveAsync(InstructionTemplates templates, int expectedVersion, CancellationToken cancellationToken);
}
