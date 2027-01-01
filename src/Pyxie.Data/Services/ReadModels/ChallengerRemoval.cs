using Pyxie.Data.Services.Internal;

namespace Pyxie.Data.Services.ReadModels;

/// <summary>What taking the challenger role from one agent, with no other getting it, would do to the project's cards, as a person is asked to confirm it.</summary>
/// <param name="AgentId">The agent the person means.</param>
/// <param name="ChallengerId">The agent that is the challenger now, or <see langword="null"/> when there is none.</param>
/// <param name="ChallengerName">The name of the agent that is the challenger now, or <see langword="null"/> when there is none.</param>
/// <param name="CardCount">The number of cards it changes: none unless the agent is the challenger.</param>
/// <param name="Revision">Identifies the challenger and exactly the cards that would change, whatever else about those cards changes meanwhile. <see cref="Inputs.ChallengerRemovalConsent.Confirmed"/> takes it. Unless the agent is the challenger it matches no removal, so it is no consent to take the role from anyone.</param>
public sealed record ChallengerRemoval(int AgentId, int? ChallengerId, string? ChallengerName, int CardCount, string Revision)
{
	/// <summary>Gets who has the role now.</summary>
	public ChallengerHolder Holder => ChallengerId is not int holder ? ChallengerHolder.Nobody : holder == AgentId ? ChallengerHolder.ThisAgent : ChallengerHolder.AnotherAgent;

	/// <summary>Gets why nothing can be taken from the agent, or <see langword="null"/> unless another agent is the challenger.</summary>
	public string? OtherChallengerRefusal => Holder == ChallengerHolder.AnotherAgent && ChallengerName is string name ? AgentStore.OtherChallengerRefusal(name) : null;

	/// <summary>Gets what happens to the cards it changes, for display only, or <see langword="null"/> when it changes none.</summary>
	public string? Notice => CardCount == 0 ? null : $"{AgentStore.UnfinishedCards(CardCount)} will no longer be challenged.";
}
