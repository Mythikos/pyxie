using System.Linq.Expressions;

using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>What every control that holds a value takes: the value, its binding, and whether a person can change it.</summary>
/// <typeparam name="TValue">The type of the value.</typeparam>
public abstract class ValueControlBase<TValue> : ControlBase
{
	/// <summary>Gets or sets the value the control shows.</summary>
	[Parameter]
	public TValue Value { get; set; } = default!;

	/// <summary>Gets or sets the callback raised with the value a person gave the control.</summary>
	[Parameter]
	public EventCallback<TValue> ValueChanged { get; set; }

	/// <summary>Gets or sets the expression the value is bound to, which names the field.</summary>
	[Parameter]
	public Expression<Func<TValue>>? ValueExpression { get; set; }

	/// <summary>Gets or sets a value indicating whether a person cannot use the control.</summary>
	[Parameter]
	public bool Disabled { get; set; }

	/// <summary>Gets or sets the id of the element a person uses. In a <see cref="Controls.Field"/> it can be left out: the label finds the field.</summary>
	[Parameter]
	public string? ElementId { get; set; }

	/// <summary>Gets or sets the field the control is in.</summary>
	[CascadingParameter]
	public Field? Field { get; set; }

	/// <summary>Gets the id of the element a label names: the control's own, or the one its field's label points at.</summary>
	protected string? LabelledId => ElementId ?? Field?.ControlId;

	/// <summary>Gets the name of the field.</summary>
	protected string? Name => FieldName.Of(ValueExpression);

	/// <summary>Takes a value a person gave the control and reports it, unless the control was disabled meanwhile. The value is taken first, as Blazor's own inputs do: the control can render again before the components around it have passed the new value down, and would write the old one over what the person is typing.</summary>
	/// <param name="value">The value.</param>
	/// <returns>A task that completes when the callback has run.</returns>
	protected Task ReportAsync(TValue value)
	{
		if (Disabled)
		{
			return Task.CompletedTask;
		}

		Value = value;

		return ValueChanged.InvokeAsync(value);
	}
}
