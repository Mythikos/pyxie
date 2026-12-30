using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>A line of text. It reports its text as it is typed.</summary>
public partial class TextInput : ValueControlBase<string>
{
	/// <summary>Gets or sets the text shown while the field is empty.</summary>
	[Parameter]
	public string? Placeholder { get; set; }

	/// <summary>Gets or sets the most characters the field takes.</summary>
	[Parameter]
	public int? MaxLength { get; set; }

	/// <summary>Gets or sets a value indicating whether the text can be read and copied but not changed.</summary>
	[Parameter]
	public bool ReadOnly { get; set; }

	/// <summary>Gets the field's element, to give it the focus.</summary>
	public ElementReference ElementRef { get; private set; }
}
