using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>Text of several lines. It reports its text as it is typed.</summary>
public partial class MemoInput : ValueControlBase<string>
{
	/// <summary>Gets or sets how many lines the field shows before it scrolls.</summary>
	[Parameter]
	public int Rows { get; set; } = 3;

	/// <summary>Gets or sets a value indicating whether the text can be read and copied but not changed.</summary>
	[Parameter]
	public bool ReadOnly { get; set; }
}
