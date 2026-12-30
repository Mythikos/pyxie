using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>The title of a <see cref="Controls.Modal"/>, which names it.</summary>
public partial class ModalTitle : ControlBase
{
	/// <summary>Gets or sets the dialog the title is in.</summary>
	[CascadingParameter]
	public required Modal Modal { get; set; }
}
