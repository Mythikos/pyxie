using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>What every control takes: its content, classes for the element it draws, and any other attribute, which goes on the element a person uses.</summary>
public abstract class ControlBase : ComponentBase
{
	/// <summary>Gets or sets what the control shows.</summary>
	[Parameter]
	public RenderFragment? ChildContent { get; set; }

	/// <summary>Gets or sets classes to add to the control's own.</summary>
	[Parameter]
	public string? Class { get; set; }

	/// <summary>Gets or sets the attributes that are not parameters, such as <c>aria-label</c>.</summary>
	[Parameter(CaptureUnmatchedValues = true)]
	public IReadOnlyDictionary<string, object>? Attributes { get; set; }

	/// <summary>Joins the classes that apply.</summary>
	/// <param name="classes">The classes, with <see langword="null"/> for each that does not apply.</param>
	/// <returns>The value of the <c>class</c> attribute.</returns>
	protected static string Classes(params IEnumerable<string?> classes)
	{
		return string.Join(' ', classes.Where(name => !string.IsNullOrEmpty(name)));
	}
}
