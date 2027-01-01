using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

using Pyxie.Web.Components.Controls;

namespace Pyxie.Web.Components.Settings;

/// <summary>The Cancel and Confirm that stand between a person and a change that cannot be taken back, with what it does to cards when that is not plain. Whoever shows it gives each question its own <c>@key</c>: a press meant for one question then never answers the next.</summary>
public partial class Confirmation : ComponentBase
{
	private readonly string _noticeId = ControlId.Next();
	private Button? _cancel;

	/// <summary>Gets or sets what is confirmed, such as "deleting Claude", which the labels of the buttons carry.</summary>
	[Parameter]
	public string Action { get; set; } = string.Empty;

	/// <summary>Gets or sets what confirming does that the person could not know, or <see langword="null"/> for nothing.</summary>
	[Parameter]
	public string? Notice { get; set; }

	/// <summary>Gets or sets the size of the buttons.</summary>
	[Parameter]
	public Size Size { get; set; }

	/// <summary>Gets or sets a value indicating whether the change is running, which disables the buttons.</summary>
	[Parameter]
	public bool Busy { get; set; }

	/// <summary>Gets or sets a value indicating whether Cancel, the safe button, gets the keyboard focus when the question appears.</summary>
	[Parameter]
	public bool TakesFocus { get; set; }

	/// <summary>Gets or sets the callback raised when Confirm is pressed.</summary>
	[Parameter]
	public EventCallback Confirmed { get; set; }

	/// <summary>Gets or sets the callback raised when Cancel is pressed.</summary>
	[Parameter]
	public EventCallback Cancelled { get; set; }

	/// <inheritdoc/>
	protected override async Task OnAfterRenderAsync(bool firstRender)
	{
		if (!firstRender || !TakesFocus || _cancel is null)
		{
			return;
		}

		try
		{
			await _cancel.ElementRef.FocusAsync();
		}
		catch (JSDisconnectedException)
		{
		}
	}

	// The second press of a double click can land on the question that took the place of the one it was meant for.
	private Task ConfirmAsync(MouseEventArgs press)
	{
		return press.Detail > 1 || Busy ? Task.CompletedTask : Confirmed.InvokeAsync();
	}
}
