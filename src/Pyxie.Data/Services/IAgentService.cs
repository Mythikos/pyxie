using Pyxie.Data.Entities;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.ReadModels;
using Pyxie.Data.Services.Results;

namespace Pyxie.Data.Services;

/// <summary>Manages the agent definitions available to cards.</summary>
public interface IAgentService
{
	/// <summary>Gets all agents ordered by name.</summary>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The agents.</returns>
	Task<IReadOnlyList<Agent>> ListAsync(CancellationToken cancellationToken);

	/// <summary>Creates an agent.</summary>
	/// <param name="input">The agent fields.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The created agent, or a failure describing why the input was rejected. At most one agent of the project resolves merge conflicts (<see cref="AgentInput.CanMerge"/>): creating a second is refused with the name of the first, also when another caller creates it at the same moment, and then nothing is created. The same holds for the challenger (<see cref="AgentInput.CanChallenge"/>).</returns>
	Task<ServiceResult<Agent>> CreateAsync(AgentInput input, CancellationToken cancellationToken);

	/// <summary>Updates an agent.</summary>
	/// <param name="id">The agent identifier.</param>
	/// <param name="input">The new agent fields.</param>
	/// <param name="challengerRemoval">What the caller knows about the cards that change when the project loses its challenger.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The updated agent, or a failure describing why the change was rejected. Dropping a role is refused while the agent has that role on a card that is not complete; otherwise that role is cleared from every complete and closed card using it, and each such card's version advances once. Giving the merge role to an agent while another agent has it is refused with that agent's name, also when another caller gets there first; an agent that already has the role keeps it, and dropping the role is never refused, because conflicts then go back to the worker. The challenger role is given under the same rule; dropping it follows the rules of <see cref="SetChallengerAsync"/> for clearing it. A refused change leaves nothing changed.</returns>
	Task<ServiceResult<Agent>> UpdateAsync(int id, AgentInput input, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken);

	/// <summary>Applies this operation only while the item still has the definition the caller read.</summary>
	/// <param name="id">The item identifier.</param>
	/// <param name="input">The replacement fields.</param>
	/// <param name="expectedRevision">The revision from <see cref="SettingsRevision"/>, or null for an unconditional request.</param>
	/// <param name="challengerRemoval">What the caller knows about the cards that change when the project loses its challenger.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The operation result, including a refusal if the item changed.</returns>
	Task<ServiceResult<Agent>> UpdateIfCurrentAsync(int id, AgentInput input, string? expectedRevision, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken);

	/// <summary>Makes an agent the project's only merge agent, or clears the merge role from every agent. Both changes are made together, so the project never has two merge agents and, when the agent is missing, never loses its current one.</summary>
	/// <param name="agentId">The agent that takes the merge role, or <see langword="null"/> to clear the role from every agent.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A failure when the agent is missing, in which case nothing is changed. Choosing the agent that already has the role succeeds and changes nothing. The role holds no card, so no card protects it (see <see cref="DeleteAsync"/>).</returns>
	Task<ServiceResult> SetMergeAgentAsync(int? agentId, CancellationToken cancellationToken);

	/// <summary>Makes an agent the project's only challenger, or leaves the project without one. Everything changes together, so the project never has two challengers and no unfinished card is left waiting for a challenger that is gone.</summary>
	/// <param name="agentId">The agent that takes the challenger role, or <see langword="null"/> to clear the role.</param>
	/// <param name="expectedChallengerId">The challenger the caller knows of, or <see langword="null"/> when it knows of none. No other agent loses the role.</param>
	/// <param name="challengerRemoval">What the caller knows about the cards that change when the project loses its challenger.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A failure when the agent is missing, or when the role is cleared while a card that is not complete must always be challenged; nothing is changed then. It is also refused, as <see cref="ServiceRefusal.ChallengerRemovalNotConfirmed"/>, when an agent other than <paramref name="expectedChallengerId"/> would lose the role, with a message that names it, and then when the cards that would change are not covered by <paramref name="challengerRemoval"/>. When nobody has the role any more, or <paramref name="agentId"/> already does, nobody loses it and the change goes through. Clearing the role otherwise sets every unfinished card that leaves the challenge to the challenger's choice to never be challenged, and advances its version once. Choosing a first challenger, or another one, changes no card.</returns>
	Task<ServiceResult> SetChallengerAsync(int? agentId, int? expectedChallengerId, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken);

	/// <summary>Says what taking the challenger role from an agent, by clearing the role, dropping it in an edit, or deleting the agent, would do to the project's cards, without changing anything. Choosing a challenger again does not undo it, so a person is asked first.</summary>
	/// <param name="agentId">The agent the person means to take the role from.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The refusal it would get when the agent is the challenger and a card must always be challenged; otherwise who the challenger is now, how many cards would change, and the revision to confirm it with. When another agent is the challenger, or nobody is, no card would change and the revision confirms nothing.</returns>
	Task<ServiceResult<ChallengerRemoval>> PreviewClearingChallengerAsync(int agentId, CancellationToken cancellationToken);

	/// <summary>Deletes an agent and clears its references on complete and closed cards, unless a card that is not complete still uses it. A refused delete leaves nothing changed.</summary>
	/// <param name="id">The agent identifier.</param>
	/// <param name="challengerRemoval">What the caller knows about the cards that change when the project loses its challenger.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A failure when the agent is missing, or is the worker or reviewer of a card that is not complete. The merge agent is deleted like any other: the merge role holds no card. Deleting the challenger follows the rules of <see cref="SetChallengerAsync"/> for clearing the role. Otherwise each card that named the agent loses the reference and its version advances once.</returns>
	Task<ServiceResult> DeleteAsync(int id, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken);

	/// <summary>Applies this operation only while the item still has the definition the caller read.</summary>
	/// <param name="id">The item identifier.</param>
	/// <param name="expectedRevision">The revision from <see cref="SettingsRevision"/>, or null for an unconditional request.</param>
	/// <param name="challengerRemoval">What the caller knows about the cards that change when the project loses its challenger.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The operation result, including a refusal if the item changed.</returns>
	Task<ServiceResult> DeleteIfCurrentAsync(int id, string? expectedRevision, ChallengerRemovalConsent challengerRemoval, CancellationToken cancellationToken);
}
