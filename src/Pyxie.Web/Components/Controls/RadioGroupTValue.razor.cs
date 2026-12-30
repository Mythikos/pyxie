using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>A segmented control: a row of <see cref="Radio{TValue}"/> choices, of which one is taken.</summary>
/// <typeparam name="TValue">The type of the choices.</typeparam>
public partial class RadioGroup<TValue> : ValueControlBase<TValue>
{
	/// <summary>Gets or sets the name that makes the choices one group in the browser.</summary>
	[Parameter]
	[EditorRequired]
	public new required string Name { get; set; }

	/// <summary>Takes a choice a person made.</summary>
	/// <param name="value">The choice.</param>
	/// <returns>A task that completes when the callback has run.</returns>
	internal Task ChooseAsync(TValue value)
	{
		return ReportAsync(value);
	}
}
