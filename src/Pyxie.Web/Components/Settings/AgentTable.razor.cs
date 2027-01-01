using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

using Pyxie.Data.Entities;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.ReadModels;
using Pyxie.Data.Services.Results;
using Pyxie.Runtime.Orchestration;
using Pyxie.Web.Components.Settings.Models;

namespace Pyxie.Web.Components.Settings;

/// <summary>Lists the agents with the roles each can take, which are set in the table itself, and opens the editor to add, change, or delete one. Every role saves as it is chosen, except that None for the challenger asks first when it would end the challenge of cards: choosing the challenger again does not bring that back, and the arrow keys choose None on their way through the radios.</summary>
public partial class AgentTable : IDisposable
{
	// The key of the None row, which no agent has.
	private const int NoAgent = 0;

	private readonly CancellationTokenSource _cts = new();

	// The Challenge radios by agent, so the focus can go back to one when the question about None is answered and its buttons go.
	private readonly Dictionary<int, ElementReference> _challengerRadios = [];
	private IReadOnlyList<Agent> _agents = [];
	private Agent? _editing;
	private bool _editorVisible;
	private bool _busy;
	private string? _error;

	// What None for the challenger would do to cards, while the person has not said whether to do it. The None radio shows as chosen meanwhile.
	private readonly ChallengerRemovalQuestion _removal = new() { OnlyTakesTheRole = true };

	// The first question leaves the focus on the radio, so the arrow keys can move on. One that follows Confirm takes it, because Confirm had it.
	private bool _focusQuestion;
	private bool _focusChallenger;

	// The rows are keyed with this number, which grows whenever a write was refused. A checkbox or a radio a person pressed shows the new state in the browser, and when the stored state stays as it was nothing tells the browser to take it back, so the rows are created again and show what is stored.
	private int _revision;

	internal bool IsEditing => _editorVisible || _busy;

	private int? ShownChallengerId => _agents.FirstOrDefault(agent => agent.CanChallenge)?.Id;

	/// <summary>Gets or sets the agent service, supplied by the framework.</summary>
	[Inject]
	public required IAgentService AgentService { get; set; }

	/// <summary>Gets or sets the announcements that make open boards read their cards again, supplied by the framework.</summary>
	[Inject]
	public required PipelineActivity Activity { get; set; }

	/// <inheritdoc/>
	public void Dispose()
	{
		_cts.Cancel();
		_cts.Dispose();
	}

	/// <inheritdoc/>
	protected override async Task OnInitializedAsync()
	{
		await LoadAsync();
	}

	/// <inheritdoc/>
	protected override async Task OnAfterRenderAsync(bool firstRender)
	{
		if (!_focusChallenger)
		{
			return;
		}

		_focusChallenger = false;
		if (!_challengerRadios.TryGetValue(ShownChallengerId ?? NoAgent, out ElementReference radio))
		{
			return;
		}

		try
		{
			await radio.FocusAsync();
		}
		catch (JSDisconnectedException)
		{
		}
	}

	private static string CommandLine(Agent agent)
	{
		return agent.Arguments.Length == 0 ? agent.Command : $"{agent.Command} {agent.Arguments}";
	}

	private async Task LoadAsync()
	{
		try
		{
			_agents = await AgentService.ListAsync(_cts.Token);

			// The question is about the challenger the table showed. Once it shows another or none, as after the editor or another tab changed it, there is nothing left to answer.
			if (_removal.Asked is ChallengerRemoval asked && asked.AgentId != ShownChallengerId)
			{
				_removal.Clear();
			}
		}
		catch (OperationCanceledException) when (_cts.IsCancellationRequested)
		{
		}
	}

	private void BeginAdd()
	{
		_error = null;
		_editing = null;
		_editorVisible = true;
	}

	private void BeginEdit(Agent agent)
	{
		_error = null;
		_editing = agent;
		_editorVisible = true;
	}

	// Whatever closed the editor, a save, a delete, or a person giving up, the list is read again, so it shows what the database holds.
	private async Task OnEditorVisibleChangedAsync(bool visible)
	{
		_editorVisible = visible;

		if (!visible)
		{
			await LoadAsync();
		}
	}

	// Each role saves at once, carrying every other field of the agent unchanged. A refusal, such as an agent a card that is not complete still needs for that role, shows its message.
	private async Task SetWorkAsync(Agent agent, bool canWork)
	{
		await RunAsync(() => UpdateAsync(agent, AgentInput.From(agent) with { CanWork = canWork }));
	}

	private async Task SetReviewAsync(Agent agent, bool canReview)
	{
		await RunAsync(() => UpdateAsync(agent, AgentInput.From(agent) with { CanReview = canReview }));
	}

	// Only one agent resolves merge conflicts, so choosing one takes the role from the agent that had it, and None takes it from whoever has it.
	private async Task SetMergeAgentAsync(int? agentId)
	{
		await RunAsync(async () => await AgentService.SetMergeAgentAsync(agentId, _cts.Token));
	}

	// The challenger is chosen the same way, except that the role is taken only from the challenger the table showed when the radio was pressed. Choosing one is also an answer to the question None asked.
	private async Task SetChallengerAsync(int agentId, int? shownChallengerId)
	{
		_removal.Clear();
		await RunChallengerAsync(async () => await AgentService.SetChallengerAsync(agentId, shownChallengerId, ChallengerRemovalConsent.NotConfirmed, _cts.Token));
	}

	// None takes the role from the challenger the table showed when it was pressed, and from no other agent. It is refused while a card must always be challenged, and waits for the person to confirm it when it would change cards. A table that showed no challenger only reads the agents again.
	private async Task ClearChallengerAsync(int? shownChallengerId)
	{
		_removal.Clear();
		_focusQuestion = false;
		await RunChallengerAsync(async () => shownChallengerId is int agentId ? await _removal.AskOrWriteAsync(AgentService, agentId, consent => WriteNoChallengerAsync(agentId, consent), _cts.Token) : null);
	}

	// A refusal creates the rows again, and with them the radio that was pressed and had the focus, so the focus goes to the radio of the challenger the project still has.
	private async Task RunChallengerAsync(Func<Task<ServiceResult?>> write)
	{
		int revision = _revision;
		await RunAsync(write);
		_focusChallenger = _revision != revision;
	}

	// The rows are created again, so the radios go back from None to the challenger the project still has.
	private void CancelNoChallenger()
	{
		if (_busy || _removal.Asked is null)
		{
			return;
		}

		_removal.Clear();
		_revision++;
		_focusChallenger = true;
	}

	private async Task ConfirmNoChallengerAsync()
	{
		if (_busy || _removal.Asked is not ChallengerRemoval asked)
		{
			return;
		}

		_focusQuestion = true;
		await RunAsync(() => _removal.WriteAsync(AgentService, asked.AgentId, consent => WriteNoChallengerAsync(asked.AgentId, consent), _cts.Token));
		_focusChallenger = _removal.Asked is null;
	}

	private Task<ServiceResult> WriteNoChallengerAsync(int agentId, ChallengerRemovalConsent consent)
	{
		return AgentService.SetChallengerAsync(null, agentId, consent, _cts.Token);
	}

	private async Task<ServiceResult?> UpdateAsync(Agent agent, AgentInput input)
	{
		ServiceResult<Agent> result = await AgentService.UpdateIfCurrentAsync(agent.Id, input, SettingsRevision.Of(agent), ChallengerRemovalConsent.NotConfirmed, _cts.Token);

		return result.Succeeded ? ServiceResult.Success() : ServiceResult.Failure(result.Error ?? "The agent could not be saved.");
	}

	// Nothing is reported when nothing was written because the person is asked first. A refusal shows its message, and the rows are created again to show what is stored, which also ends a question whose None radio they reset.
	private void Report(ServiceResult? result)
	{
		if (result is null)
		{
			return;
		}

		if (!result.Succeeded)
		{
			_error = result.Error;
			_removal.Clear();
			_revision++;
		}
		else
		{
			// Losing a role can change cards, so open boards read them again.
			Activity.NotifyCardsChanged();
		}
	}

	// Whatever the outcome, the list is read again so the table shows what the database holds.
	private async Task RunAsync(Func<Task<ServiceResult?>> write)
	{
		using var lease = AcquireProject(out _error);
		if (lease is null)
		{
			return;
		}

		_busy = true;
		_error = null;

		try
		{
			Report(await write());
			await LoadAsync();
		}
		catch (OperationCanceledException) when (_cts.IsCancellationRequested)
		{
		}
		finally
		{
			_busy = false;
		}
	}
}
