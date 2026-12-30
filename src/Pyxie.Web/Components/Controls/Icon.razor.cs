using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>One of Ant Design's icons, as tall as the text it stands in and in its color. It is decoration: whatever it stands for is said in text or in the <c>aria-label</c> of the control it is in.</summary>
public partial class Icon : ControlBase
{
	/// <summary>Gets or sets the icon.</summary>
	[Parameter]
	[EditorRequired]
	public IconName Name { get; set; }

	private string NameClass => WordStart().Replace(Name.ToString(), "-$0").ToLowerInvariant();

	[GeneratedRegex("(?<!^)[A-Z]")]
	private static partial Regex WordStart();
}
