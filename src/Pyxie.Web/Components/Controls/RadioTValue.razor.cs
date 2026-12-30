using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>One choice of a <see cref="RadioGroup{TValue}"/>.</summary>
/// <typeparam name="TValue">The type of the choices.</typeparam>
public partial class Radio<TValue> : ControlBase
{
	/// <summary>Gets or sets the choice.</summary>
	[Parameter]
	[EditorRequired]
	public required TValue Value { get; set; }

	/// <summary>Gets or sets the group the choice is in.</summary>
	[CascadingParameter]
	public required RadioGroup<TValue> Group { get; set; }

	private bool IsChosen => EqualityComparer<TValue>.Default.Equals(Group.Value, Value);
}
