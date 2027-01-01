using Pyxie.Data.Instructions;

namespace Pyxie.Data.Entities;

/// <summary>The effective instructions of one project, with the version a save must still match.</summary>
/// <param name="Templates">The worker, reviewer, and challenger briefings.</param>
/// <param name="Version">The saved revision, or zero before the first edit.</param>
public sealed record InstructionSettings(InstructionTemplates Templates, int Version);
