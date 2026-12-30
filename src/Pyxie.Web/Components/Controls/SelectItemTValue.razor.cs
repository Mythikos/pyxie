using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>One choice of a <see cref="Select{TValue}"/>.</summary>
/// <typeparam name="TValue">The type of the choices.</typeparam>
public partial class SelectItem<TValue> : ControlBase
{
	/// <summary>Gets or sets the choice.</summary>
	[Parameter]
	[EditorRequired]
	public required TValue Value { get; set; }

	/// <summary>Gets or sets the select the item is in.</summary>
	[CascadingParameter]
	public required Select<TValue> Select { get; set; }

	/// <summary>Gets or sets a value indicating whether the item is drawn as what the closed select shows, which only the chosen one is, not in the list.</summary>
	[CascadingParameter(Name = "SelectionOnly")]
	public bool SelectionOnly { get; set; }
}
