using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

using Pyxie.Web.Components.Controls;
using Pyxie.Web.Components.Settings.Models;

namespace Pyxie.Web.Components.Settings;

/// <summary>The footer of an editor dialog: Cancel and Save, and for an item that already exists a Delete that asks for confirmation in place. Confirming puts Cancel where Delete was, so a second click on the same spot backs out instead of deleting. A save that would end the challenge of cards asks in the same place. The keyboard focus follows: the question hands it to its Cancel, and the button that was pressed gets it back when the question ends and the dialog stays.</summary>
public partial class EditorFooter : ComponentBase
{
	private Button? _delete;
	private Button? _save;
	private bool _confirmingDelete;
	private bool _wasVisible;

	// Where the focus goes once the next render has put the button there: the button that had it was replaced, which would leave it nowhere.
	private bool _focusDelete;
	private bool _focusSave;

	/// <summary>Gets or sets the name of the item being edited, which the labels of the confirmation buttons carry.</summary>
	[Parameter]
	public string Subject { get; set; } = string.Empty;

	/// <summary>Gets or sets a value indicating whether the dialog is shown. A dialog that is shown again starts without a pending confirmation.</summary>
	[Parameter]
	public bool Visible { get; set; }

	/// <summary>Gets or sets a value indicating whether the item exists and can be deleted, which a new item cannot.</summary>
	[Parameter]
	public bool Deletable { get; set; }

	/// <summary>Gets or sets a value indicating whether a save or a delete is running, which disables every button.</summary>
	[Parameter]
	public bool Busy { get; set; }

	/// <summary>Gets or sets the question the editor asks before it loses the project's challenger, or <see langword="null"/> for an editor that cannot. While it is asked, the footer shows it in place of its buttons, or with the confirmation of a delete. The footer reads it as it is when a callback has ended, before the editor has rendered again.</summary>
	[Parameter]
	public ChallengerRemovalQuestion? Removal { get; set; }

	/// <summary>Gets or sets the callback raised when Save is pressed.</summary>
	[Parameter]
	public EventCallback SaveRequested { get; set; }

	/// <summary>Gets or sets the callback raised when a save that <see cref="Removal"/> asked about was confirmed.</summary>
	[Parameter]
	public EventCallback SaveConfirmed { get; set; }

	/// <summary>Gets or sets the callback raised when Cancel is pressed.</summary>
	[Parameter]
	public EventCallback CancelRequested { get; set; }

	/// <summary>Gets or sets the callback raised when Delete is pressed, before the footer asks for confirmation, so the editor can find out what the confirmation has to say.</summary>
	[Parameter]
	public EventCallback DeleteStarting { get; set; }

	/// <summary>Gets or sets the callback raised when deleting was confirmed. The footer waits for it to finish and then asks for no more confirmation, so a refused delete leaves the dialog as it was, unless <see cref="Removal"/> asks again.</summary>
	[Parameter]
	public EventCallback DeleteRequested { get; set; }

	/// <inheritdoc/>
	protected override void OnParametersSet()
	{
		if (Visible && !_wasVisible)
		{
			_confirmingDelete = false;
		}

		_wasVisible = Visible;
	}

	/// <inheritdoc/>
	protected override async Task OnAfterRenderAsync(bool firstRender)
	{
		try
		{
			if (_focusDelete || _focusSave)
			{
				Button? target = _focusDelete ? _delete : _save;
				_focusDelete = false;
				_focusSave = false;

				// A change that went through closes the dialog, and there is nothing in it to focus then.
				if (Visible && target is not null)
				{
					await target.ElementRef.FocusAsync();
				}
			}
		}
		catch (JSDisconnectedException)
		{
		}
	}

	private async Task BeginDeleteAsync()
	{
		await DeleteStarting.InvokeAsync();
		_confirmingDelete = true;
	}

	private void CancelDelete()
	{
		if (Busy)
		{
			return;
		}

		Removal?.Clear();
		_confirmingDelete = false;
		_focusDelete = true;
	}

	private async Task ConfirmDeleteAsync()
	{
		await DeleteRequested.InvokeAsync();
		if (Removal?.Asked is null)
		{
			_confirmingDelete = false;
			_focusDelete = true;
		}
	}

	private void CancelSave()
	{
		if (Busy)
		{
			return;
		}

		Removal?.Clear();
		_focusSave = true;
	}

	private async Task ConfirmSaveAsync()
	{
		await SaveConfirmed.InvokeAsync();
		_focusSave = Removal?.Asked is null;
	}
}
