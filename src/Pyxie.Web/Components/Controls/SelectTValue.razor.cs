using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>A choice of one <see cref="SelectItem{TValue}"/> from a list that opens below it. The <c>pyx-select</c> element in <c>controls.js</c> opens and closes the list in the browser and moves through it with the keyboard; choosing presses the item, which is reported here. The content is drawn twice: in the list, and as the chosen item the closed select shows.</summary>
/// <typeparam name="TValue">The type of the choices.</typeparam>
public partial class Select<TValue> : ValueControlBase<TValue>
{
	private readonly string _listId = ControlId.Next();
	private readonly string _selectionId = ControlId.Next();

	/// <summary>Gets or sets the id of the element that names the select, when it is not in a <see cref="Controls.Field"/>.</summary>
	[Parameter]
	public string? AriaLabelledBy { get; set; }

	/// <summary>Determines whether a value is the one chosen.</summary>
	/// <param name="value">The value.</param>
	/// <returns><see langword="true"/> when it is.</returns>
	internal bool IsChosen(TValue value)
	{
		return EqualityComparer<TValue>.Default.Equals(Value, value);
	}

	/// <summary>Takes the item a person chose.</summary>
	/// <param name="value">The item's value.</param>
	/// <returns>A task that completes when the callback has run.</returns>
	internal Task ChooseAsync(TValue value)
	{
		return IsChosen(value) ? Task.CompletedTask : ReportAsync(value);
	}
}
