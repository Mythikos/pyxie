using Pyxie.Data.Entities;
using Pyxie.Data.Enums;

namespace Pyxie.Data.Services.Pipeline;

/// <summary>A round the pipeline has opened and now owns: what to run, for which card, with what context. The round stays open until its result is recorded.</summary>
/// <param name="CardId">The card identifier.</param>
/// <param name="CardName">The card's name, for commit and merge messages and the agent's <see cref="AgentArgumentTokens.CardName"/> token.</param>
/// <param name="RoundId">The round identifier, which the pipeline passes back to <see cref="ICardPipelineService.RecordResultAsync"/>.</param>
/// <param name="Sequence">The one-based position of the round in the card's history.</param>
/// <param name="Kind">The stage to run.</param>
/// <param name="Attempt">The attempt of the card's run the round belongs to.</param>
/// <param name="Agent">The agent to invoke, as copied when the round opened; <see langword="null"/> for gate and merge rounds.</param>
/// <param name="Briefing">The context to give the agent; <see langword="null"/> for gate and merge rounds.</param>
public sealed record PipelineWork(int CardId, string CardName, int RoundId, int Sequence, RoundKind Kind, int Attempt, AgentSnapshot? Agent, string? Briefing)
{
	/// <summary>The note of a challenge round that errored because the challenger declined a card that is always challenged.</summary>
	public const string CannotDeclineNote = "This card is always challenged.";

	/// <summary>Gets a value indicating whether the agent may decline the round, taken when the round opened: true only for a challenge round of a card that leaves the challenge to the challenger's choice. A challenger that declines when it may not has broken the round (<see cref="CannotDeclineNote"/>).</summary>
	public bool MayDecline { get; init; }

	/// <summary>Gets the fixed harness prompt recorded when the round opened, or null for stages that run no agent.</summary>
	public string? LaunchMessage { get; internal init; } = Kind.RunsAgent() ? PipelineContract.Prompt : null;
}
