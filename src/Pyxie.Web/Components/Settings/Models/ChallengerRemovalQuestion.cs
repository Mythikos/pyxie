using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.ReadModels;
using Pyxie.Data.Services.Results;

namespace Pyxie.Web.Components.Settings.Models;

/// <summary>Asks a person before a change that takes the challenger role from an agent ends the challenge of cards, which choosing the challenger again does not undo. Every control that can lose the challenger asks through one of these. What is confirmed is what was shown, for the agent it was shown for: when the cards change before the write, nothing is written and the person is asked again about what would happen now, and when another agent has the role by then, it keeps it.</summary>
public sealed class ChallengerRemovalQuestion
{
	// The write a press asks for, and one more when what would happen has changed but there is still nothing to ask.
	private const int MaxWrites = 2;

	// What the last preview found, kept for the write also when there was nothing to ask.
	private ChallengerRemoval? _previewed;

	/// <summary>Gets a value indicating whether taking the role away is all the change does, so that it is done once nobody has the role. Any other change is still written then, and the service answers for what else became of the agent.</summary>
	public required bool OnlyTakesTheRole { get; init; }

	/// <summary>Gets what the person is being asked to confirm, or <see langword="null"/> when nothing is. Each question is an object of its own, also when it reads like the one before.</summary>
	public ChallengerRemoval? Asked => _previewed is { Holder: ChallengerHolder.ThisAgent, CardCount: > 0 } ? _previewed : null;

	/// <summary>Withdraws the question and forgets what was previewed.</summary>
	public void Clear()
	{
		_previewed = null;
	}

	/// <summary>Finds out what taking the role from an agent would do, which asks the question when it would change cards.</summary>
	/// <param name="service">The agent service.</param>
	/// <param name="agentId">The agent that would lose the role.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>What was found, or why the agent must keep the role.</returns>
	public async Task<ServiceResult<ChallengerRemoval>> PreviewAsync(IAgentService service, int agentId, CancellationToken cancellationToken)
	{
		_previewed = null;
		ServiceResult<ChallengerRemoval> preview = await service.PreviewClearingChallengerAsync(agentId, cancellationToken);
		_previewed = preview.Value;

		return preview;
	}

	/// <summary>Writes a change that takes the role from an agent at once when it changes no card, and asks the question otherwise.</summary>
	/// <param name="service">The agent service.</param>
	/// <param name="agentId">The agent that would lose the role.</param>
	/// <param name="write">The change, given the consent to pass on.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The outcome of the change, or <see langword="null"/> when nothing was written because the person is asked.</returns>
	public Task<ServiceResult?> AskOrWriteAsync(IAgentService service, int agentId, Func<ChallengerRemovalConsent, Task<ServiceResult>> write, CancellationToken cancellationToken)
	{
		_previewed = null;

		return WriteAsync(service, agentId, write, cancellationToken);
	}

	/// <summary>Writes a change for exactly what the last preview found, which the person has confirmed when there was something to ask. Without a preview that found the agent to be the challenger it previews first. The question is over, unless the cards that would change are others by now.</summary>
	/// <param name="service">The agent service.</param>
	/// <param name="agentId">The agent that would lose the role.</param>
	/// <param name="write">The change, given the consent to pass on.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The outcome of the change, or <see langword="null"/> when nothing was written because the person is asked. It is a failure that names the challenger when that is another agent by now.</returns>
	public async Task<ServiceResult?> WriteAsync(IAgentService service, int agentId, Func<ChallengerRemovalConsent, Task<ServiceResult>> write, CancellationToken cancellationToken)
	{
		// Only what was found about this agent as the challenger can have been confirmed. Anything else is looked up again, because it may be over by now.
		ChallengerRemoval? removal = _previewed is { Holder: ChallengerHolder.ThisAgent } ? _previewed : null;
		_previewed = null;
		for (int writes = 0; writes < MaxWrites; writes++)
		{
			if (removal is null)
			{
				ServiceResult<ChallengerRemoval> preview = await PreviewAsync(service, agentId, cancellationToken);
				if (preview is not { Succeeded: true, Value: ChallengerRemoval found })
				{
					return ServiceResult.Failure(preview.Error ?? "The challenger could not be removed.");
				}

				if (Asked is not null)
				{
					return null;
				}

				removal = found;
				_previewed = null;
			}

			if (removal.OtherChallengerRefusal is string refusal)
			{
				return ServiceResult.Failure(refusal);
			}

			if (removal.Holder == ChallengerHolder.Nobody && OnlyTakesTheRole)
			{
				return ServiceResult.Success();
			}

			ServiceResult result = await write(ChallengerRemovalConsent.Confirmed(removal.Revision));
			if (result.Refusal != ServiceRefusal.ChallengerRemovalNotConfirmed)
			{
				return result;
			}

			removal = null;
		}

		return ServiceResult.Failure("The challenger or its cards kept changing, so nothing was changed. Try again.");
	}
}
