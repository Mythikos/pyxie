using Microsoft.AspNetCore.Components;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Instructions;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Results;
using Pyxie.Data.Transfer;
using Pyxie.Runtime.Orchestration;

namespace Pyxie.Web.Components.Settings;

/// <summary>Edits every role's instructions as a single versioned project setting, keeping their independent drafts while switching roles.</summary>
public partial class InstructionSettingsEditor : IDisposable
{
	private readonly CancellationTokenSource _disposed = new();
	private InstructionSettings? _saved;
	private InstructionTemplates _draft = InstructionTemplates.Default;
	private RoundKind _role = RoundKind.Work;
	private string? _error;
	private bool _saving;

	/// <summary>Gets or sets the project's instruction settings.</summary>
	[Inject]
	public required IInstructionSettingsService SettingsService { get; set; }

	/// <summary>Gets or sets the service that announces a successful change to the other open editors.</summary>
	[Inject]
	public required PipelineActivity Activity { get; set; }

	internal bool IsEditing => HasChanges || _saving;

	// Settings ignores its own synchronous broadcast, keeping the active editor, cursor and preview.
	internal bool AnnouncingSave { get; private set; }

	private bool HasChanges => _saved is not null && _draft != _saved.Templates;

	/// <inheritdoc/>
	public void Dispose()
	{
		_disposed.Cancel();
		_disposed.Dispose();
	}

	/// <inheritdoc/>
	protected override async Task OnInitializedAsync()
	{
		using var lease = AcquireProject(out _error);
		if (lease is not null)
		{
			try
			{
				_saved = await SettingsService.GetAsync(_disposed.Token);
				_draft = _saved.Templates;
			}
			catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
			{
			}
		}
	}

	private static string Of(InstructionTemplates templates, RoundKind role)
	{
		return role switch
		{
			RoundKind.Work => templates.Worker,
			RoundKind.Review => templates.Reviewer,
			RoundKind.Challenge => templates.Challenger,
			_ => throw new ArgumentOutOfRangeException(nameof(role), role, "This role has no instructions to edit."),
		};
	}

	private static InstructionTemplates With(InstructionTemplates templates, RoundKind role, string text)
	{
		return role switch
		{
			RoundKind.Work => templates with { Worker = text },
			RoundKind.Review => templates with { Reviewer = text },
			RoundKind.Challenge => templates with { Challenger = text },
			_ => throw new ArgumentOutOfRangeException(nameof(role), role, "This role has no instructions to edit."),
		};
	}

	private void RestoreDefault(RoundKind role)
	{
		_draft = With(_draft, role, Of(InstructionTemplates.Default, role));
		_error = null;
	}

	private async Task SaveAsync()
	{
		if (_disposed.IsCancellationRequested || _saving || !HasChanges || _saved is null)
		{
			return;
		}

		using var lease = AcquireProject(out _error);
		if (lease is null)
		{
			return;
		}

		_saving = true;
		try
		{
			ServiceResult<InstructionSettings> result = await SettingsService.SaveAsync(_draft, _saved.Version, _disposed.Token);
			if (result is { Succeeded: true, Value: InstructionSettings updated })
			{
				_saved = updated;
				AnnouncingSave = true;
				Activity.NotifySettingsChanged(lease.Project.Id, TransferSection.Instructions);
			}
			else
			{
				_error = result.Error;
			}
		}
		catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
		{
		}
		finally
		{
			AnnouncingSave = false;
			_saving = false;
		}
	}
}
