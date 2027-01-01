using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

using Pyxie.Data.Entities;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Results;
using Pyxie.Runtime.Orchestration;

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
	private string? _challengerNotice;
	private bool _focusChallenger;

	// The rows are keyed with this number, which grows whenever a write was refused. A checkbox or a radio a person pressed shows the new state in the browser, and when the stored state stays as it was nothing tells the browser to take it back, so the rows are created again and show what is stored.
	private int _revision;

	internal bool IsEditing => _editorVisible || _busy;

	// Another way to lose the challenger, such as the editor or another tab, answers the question.
	private bool IsConfirmingNoChallenger => _challengerNotice is not null && _agents.Any(agent => agent.CanChallenge);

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
		if (!_challengerRadios.TryGetValue(_agents.FirstOrDefault(agent => agent.CanChallenge)?.Id ?? NoAgent, out ElementReference radio))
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
		await RunAsync(() => AgentService.SetMergeAgentAsync(agentId, _cts.Token));
	}

	// The challenger is chosen the same way, and choosing one is also an answer to the question None asked.
	private async Task SetChallengerAsync(int agentId)
	{
		_challengerNotice = null;
		await RunAsync(() => AgentService.SetChallengerAsync(agentId, _cts.Token));
	}

	// None is refused while a card must always be challenged, and waits for the person to confirm it when it would change cards.
	private async Task ClearChallengerAsync()
	{
		_challengerNotice = null;
		await ExecuteAsync(async () =>
		{
			ServiceResult<string?> preview = await AgentService.PreviewClearingChallengerAsync(_cts.Token);
			if (!preview.Succeeded)
			{
				Report(ServiceResult.Failure(preview.Error ?? "The challenger could not be removed."));
			}
			else if (preview.Value is string notice)
			{
				_challengerNotice = notice;
			}
			else
			{
				Report(await AgentService.SetChallengerAsync(null, _cts.Token));
			}
		});
	}

	// The rows are created again, so the radios go back from None to the challenger the project still has.
	private void CancelNoChallenger()
	{
		if (_busy || !IsConfirmingNoChallenger)
		{
			return;
		}

		_challengerNotice = null;
		_revision++;
		_focusChallenger = true;
	}

	private async Task ConfirmNoChallengerAsync()
	{
		if (_busy || !IsConfirmingNoChallenger)
		{
			return;
		}

		_challengerNotice = null;
		await RunAsync(() => AgentService.SetChallengerAsync(null, _cts.Token));
		_focusChallenger = true;
	}

	private async Task<ServiceResult> UpdateAsync(Agent agent, AgentInput input)
	{
		ServiceResult<Agent> result = await AgentService.UpdateIfCurrentAsync(agent.Id, input, SettingsRevision.Of(agent), _cts.Token);

		return result.Succeeded ? ServiceResult.Success() : ServiceResult.Failure(result.Error ?? "The agent could not be saved.");
	}

	private async Task RunAsync(Func<Task<ServiceResult>> write)
	{
		await ExecuteAsync(async () => Report(await write()));
	}

	// A refusal shows its message, and the rows are created again to show what is stored, which also ends a question whose None radio they reset.
	private void Report(ServiceResult result)
	{
		if (!result.Succeeded)
		{
			_error = result.Error;
			_challengerNotice = null;
			_revision++;
		}
		else
		{
			// Losing a role can change cards, so open boards read them again.
			Activity.NotifyCardsChanged();
		}
	}

	// Whatever the outcome, the list is read again so the table shows what the database holds.
	private async Task ExecuteAsync(Func<Task> action)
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
			await action();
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
