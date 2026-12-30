namespace Pyxie.Web.Components.Controls;

/// <summary>How a person asked to close a dialog, as the <c>pyx-modal</c> element in <c>controls.js</c> reports it.</summary>
public sealed class ModalDismissEventArgs : EventArgs
{
	/// <summary>Gets or sets a value indicating whether they pressed Escape. Otherwise they pressed the backdrop.</summary>
	public bool ByEscape { get; set; }
}
