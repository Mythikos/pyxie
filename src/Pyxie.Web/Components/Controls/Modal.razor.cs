using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>A dialog over the page. Whoever shows it decides whether it is open: Escape and a press on the backdrop only ask, through <see cref="Closing"/> and then <see cref="VisibleChanged"/>. A dialog that closed keeps its content, hidden. The <c>pyx-modal</c> element in <c>controls.js</c> gives the first field the focus when the dialog opens and keeps the focus in it.</summary>
public partial class Modal : ControlBase
{
	private bool _wasOpened;

	/// <summary>Gets or sets a value indicating whether the dialog is open.</summary>
	[Parameter]
	public bool Visible { get; set; }

	/// <summary>Gets or sets the callback raised with <see langword="false"/> when a person closes the dialog with Escape or the backdrop.</summary>
	[Parameter]
	public EventCallback<bool> VisibleChanged { get; set; }

	/// <summary>Gets or sets the callback that can refuse a person's request to close the dialog.</summary>
	[Parameter]
	public EventCallback<ModalClosingEventArgs> Closing { get; set; }

	/// <summary>Gets or sets a value indicating whether a dialog taller than the window scrolls its body, so its title and buttons stay in view.</summary>
	[Parameter]
	public bool Scrollable { get; set; }

	/// <summary>Gets or sets the width of the dialog.</summary>
	[Parameter]
	public ModalSize Size { get; set; }

	/// <summary>Gets the id of the title, which names the dialog.</summary>
	internal string TitleId { get; } = ControlId.Next();

	/// <inheritdoc/>
	protected override void OnParametersSet()
	{
		_wasOpened |= Visible;
	}

	// A request that arrives after the dialog was closed, such as a second press of Escape, is out of date.
	private async Task OnDismissAsync(ModalDismissEventArgs e)
	{
		if (!Visible)
		{
			return;
		}

		ModalClosingEventArgs closing = new(e.ByEscape);
		await Closing.InvokeAsync(closing);
		if (!closing.Cancel)
		{
			await VisibleChanged.InvokeAsync(false);
		}
	}
}
