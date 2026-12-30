namespace Pyxie.Web.Components.Controls;

/// <summary>A person's request to close a dialog, which can be refused.</summary>
/// <param name="byEscape">Whether they pressed Escape. Otherwise they pressed the backdrop.</param>
public sealed class ModalClosingEventArgs(bool byEscape) : EventArgs
{
	/// <summary>Gets a value indicating whether they pressed Escape. Otherwise they pressed the backdrop.</summary>
	public bool ByEscape { get; } = byEscape;

	/// <summary>Gets or sets a value indicating whether the dialog stays open.</summary>
	public bool Cancel { get; set; }
}
