using Pyxie.Data.Entities;
using Pyxie.Data.Instructions;

namespace Pyxie.Data.Services.Pipeline;

/// <summary>What the open project's settings contribute to a card's run, read in the same transaction that advances the card: whether any gate is enabled, the project's merge agent, and its challenger.</summary>
/// <param name="HasGates">Whether at least one gate is enabled.</param>
/// <param name="Merger">The agent that resolves merge conflicts, or <see langword="null"/> when the project has none and conflicts go back to the card's worker.</param>
/// <param name="Challenger">The agent that challenges cards, or <see langword="null"/> when the project has none.</param>
/// <param name="Instructions">The current project instructions as read in the transaction opening the round.</param>
internal sealed record PipelineSetup(bool HasGates, Agent? Merger, Agent? Challenger, InstructionTemplates Instructions);
