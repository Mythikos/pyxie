using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>An error or a warning a screen reader reads out as soon as it appears.</summary>
public partial class Alert : ControlBase
{
	/// <summary>Gets or sets what the alert is: <see cref="Color.Warning"/>, or an error for any other color.</summary>
	[Parameter]
	public Color Color { get; set; } = Color.Danger;
}
