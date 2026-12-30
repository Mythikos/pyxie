using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>The label of a <see cref="Controls.Field"/>.</summary>
public partial class FieldLabel : ControlBase
{
	/// <summary>Gets or sets the id of the element the label names, for a field that has an id of its own.</summary>
	[Parameter]
	public string? For { get; set; }

	/// <summary>Gets or sets a value indicating whether the label marks the field as required.</summary>
	[Parameter]
	public bool RequiredIndicator { get; set; }

	/// <summary>Gets or sets the field the label is in.</summary>
	[CascadingParameter]
	public Field? Field { get; set; }
}
