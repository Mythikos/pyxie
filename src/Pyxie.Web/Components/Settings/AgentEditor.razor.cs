using Microsoft.AspNetCore.Components;

using Pyxie.Data.Entities;
using Pyxie.Data.Limits;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Results;
using Pyxie.Runtime.Orchestration;
using Pyxie.Web.Components.Settings.Models;

namespace Pyxie.Web.Components.Settings;

/// <summary>A modal form that creates a new agent or edits an existing one, and deletes an existing one. It hides itself when it is done, and whoever shows it reads the agents again then.</summary>
public partial class AgentEditor : IDisposable
{
	private readonly CancellationTokenSource _cts = new();

	// The agent the form was filled from, which Save and Delete write, and whether the editor can still act.
	private readonly EditorOpening<Agent> _opening = new();
	private AgentFormModel _model = AgentFormModel.CreateNew();
	private readonly ChallengerRemovalQuestion _removal = new() { OnlyTakesTheRole = false };
	private bool _busy;
	private string? _nameError;
	private string? _commandError;
	private string? _argumentsError;
	private string? _serviceError;

	/// <summary>Gets or sets a value indicating whether the editor is shown.</summary>
	[Parameter]
	public bool Visible { get; set; }

	/// <summary>Gets or sets the callback raised when the editor is shown or hidden.</summary>
	[Parameter]
	public EventCallback<bool> VisibleChanged { get; set; }

	/// <summary>Gets or sets the agent to edit, or <see langword="null"/> to create a new agent.</summary>
	[Parameter]
	public Agent? Agent { get; set; }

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
	protected override void OnParametersSet()
	{
		if (!_opening.Follow(Visible, Agent))
		{
			return;
		}

		_model = _opening.Subject is null ? AgentFormModel.CreateNew() : AgentFormModel.FromAgent(_opening.Subject);
		_nameError = null;
		_commandError = null;
		_argumentsError = null;
		_serviceError = null;
		_busy = false;
		_removal.Clear();
	}

	// Save, Delete, and Cancel act only while the editor is open and nothing is running, whatever the browser shows: a click the person made while the app was busy with the last one is handled once that has ended, when the closed modal's buttons are enabled again.
	private bool CanAct => _opening.IsOpen && !_busy;

	private static string? CheckRequired(string value, int maxLength, string label)
	{
		string trimmed = value.Trim();
		if (trimmed.Length == 0)
		{
			return $"{label} is required.";
		}

		return trimmed.Length > maxLength ? $"{label} must be {maxLength} characters or fewer." : null;
	}

	private bool Validate()
	{
		_nameError = CheckRequired(_model.Name, PyxieLimits.MaxNameLength, "Name");
		_commandError = CheckRequired(_model.Command, PyxieLimits.MaxCommandLength, "Command");
		_argumentsError = AgentInputRules.ValidateArguments(_model.Arguments);
		return _nameError is null && _commandError is null && _argumentsError is null;
	}

	// A changed role is a new answer to the question, so a save asks afresh.
	private void SetCanChallenge(bool canChallenge)
	{
		_model.CanChallenge = canChallenge;
		_removal.Clear();
	}

	// Saving an agent that drops the challenger role asks first when cards would no longer be challenged. The form stays as it is meanwhile, and confirming saves what it holds then.
	private async Task SaveAsync()
	{
		await RunAsync(async () =>
		{
			if (!Validate())
			{
				return null;
			}

			AgentInput input = _model.ToInput();
			if (_opening.Subject is not Agent subject)
			{
				return Outcome(await AgentService.CreateAsync(input, _cts.Token));
			}

			return subject.CanChallenge && !input.CanChallenge
				? await _removal.AskOrWriteAsync(AgentService, subject.Id, consent => UpdateAsync(subject, input, consent), _cts.Token)
				: await UpdateAsync(subject, input, ChallengerRemovalConsent.NotConfirmed);
		});
	}

	private async Task ConfirmSaveAsync()
	{
		await RunAsync(async () =>
		{
			if (_removal.Asked is null || _opening.Subject is not Agent subject)
			{
				return null;
			}

			if (!Validate())
			{
				_removal.Clear();
				return null;
			}

			AgentInput input = _model.ToInput();

			return await _removal.WriteAsync(AgentService, subject.Id, consent => UpdateAsync(subject, input, consent), _cts.Token);
		});
	}

	// The one confirmation of a delete also says what losing the challenger does. What refuses the delete is said once it is confirmed, whatever the reason.
	private async Task BeginDeleteAsync()
	{
		_removal.Clear();
		if (_opening.Subject is not { CanChallenge: true } subject)
		{
			return;
		}

		await RunAsync(async () =>
		{
			await _removal.PreviewAsync(AgentService, subject.Id, _cts.Token);

			return null;
		});
	}

	// A refusal, such as an agent a card still needs, shows in the dialog and leaves the agent as it was.
	private async Task DeleteAsync()
	{
		await RunAsync(async () =>
		{
			if (_opening.Subject is not Agent subject)
			{
				return null;
			}

			return subject.CanChallenge
				? await _removal.WriteAsync(AgentService, subject.Id, consent => DeleteAsync(subject, consent), _cts.Token)
				: await DeleteAsync(subject, ChallengerRemovalConsent.NotConfirmed);
		});
	}

	private Task<ServiceResult> DeleteAsync(Agent subject, ChallengerRemovalConsent consent)
	{
		return AgentService.DeleteIfCurrentAsync(subject.Id, SettingsRevision.Of(subject), consent, _cts.Token);
	}

	private async Task<ServiceResult> UpdateAsync(Agent subject, AgentInput input, ChallengerRemovalConsent consent)
	{
		return Outcome(await AgentService.UpdateIfCurrentAsync(subject.Id, input, SettingsRevision.Of(subject), consent, _cts.Token));
	}

	private static ServiceResult Outcome(ServiceResult<Agent> result)
	{
		return result.Succeeded ? ServiceResult.Success() : ServiceResult.Failure(result.Error ?? "The agent could not be saved.", result.Refusal);
	}

	// Runs one action at a time, and only while the editor can act. An action returns its outcome, or nothing when it wrote nothing and the form stays.
	private async Task RunAsync(Func<Task<ServiceResult?>> action)
	{
		using var lease = AcquireProject(out _serviceError);
		if (lease is null || !CanAct)
		{
			return;
		}

		_serviceError = null;
		_busy = true;

		try
		{
			ServiceResult? result = await action();
			if (result is { Succeeded: true })
			{
				await FinishChangeAsync();
			}
			else
			{
				_serviceError = result?.Error;
			}
		}
		catch (OperationCanceledException) when (_cts.IsCancellationRequested)
		{
		}
		finally
		{
			_busy = false;
		}
	}

	private async Task CancelAsync()
	{
		if (!CanAct)
		{
			return;
		}

		await FinishAsync();
	}

	// The modal reports a close the person made, with Escape or the backdrop. Only a close is passed on, and only while the editor is open, so the parent alone shows the editor.
	private async Task OnModalVisibleChangedAsync(bool visible)
	{
		if (!visible && _opening.IsOpen)
		{
			await FinishAsync();
		}
	}

	// A changed agent may have changed cards too: a dropped role is taken off finished cards, and losing the challenger ends the challenge of unfinished ones.
	private async Task FinishChangeAsync()
	{
		Activity.NotifyCardsChanged();
		await FinishAsync();
	}

	// The editor has done its work or was cancelled: it acts no more until it is shown again, and asks whoever shows it to hide it.
	private async Task FinishAsync()
	{
		_opening.Finish();
		await VisibleChanged.InvokeAsync(false);
	}
}
