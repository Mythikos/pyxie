using System.Globalization;

using Microsoft.AspNetCore.Components;

namespace Pyxie.Web.Components.Controls;

/// <summary>A whole number, typed or stepped with the arrow keys and the arrows beside it. <c>controls.js</c> keeps everything but digits out of the field, and steps for the arrow keys. A number that is typed is reported as it is; leaving the field brings it between <see cref="Min"/> and <see cref="Max"/>.</summary>
public partial class NumericPicker : ValueControlBase<int>
{
	// What the field holds, which is not always a number while a person types, and the value that goes with it.
	private string _text = string.Empty;
	private int? _shown;

	/// <summary>Gets or sets the least number.</summary>
	[Parameter]
	public int Min { get; set; }

	/// <summary>Gets or sets the greatest number.</summary>
	[Parameter]
	public int Max { get; set; } = int.MaxValue;

	/// <inheritdoc/>
	protected override void OnParametersSet()
	{
		if (Value != _shown)
		{
			Show(Value);
		}
	}

	private void Show(int value)
	{
		_shown = value;
		_text = value.ToString(CultureInfo.InvariantCulture);
	}

	private Task TypeAsync(string? text)
	{
		_text = text ?? string.Empty;
		if (!int.TryParse(_text, NumberStyles.None, CultureInfo.InvariantCulture, out int value))
		{
			return Task.CompletedTask;
		}

		_shown = value;

		return ReportAsync(value);
	}

	private Task CommitAsync()
	{
		return TakeAsync(Typed());
	}

	private Task StepAsync(int step)
	{
		return TakeAsync(Typed() + step);
	}

	// The number in the field, or the bound it is past: an empty field is below the least, and one with too many digits for a number is above the greatest.
	private long Typed()
	{
		return _text.Length == 0 ? Min : long.TryParse(_text, NumberStyles.None, CultureInfo.InvariantCulture, out long value) ? value : Max;
	}

	private Task TakeAsync(long value)
	{
		if (Disabled)
		{
			return Task.CompletedTask;
		}

		int taken = (int)Math.Clamp(value, Min, Max);
		Show(taken);

		return taken == Value ? Task.CompletedTask : ReportAsync(taken);
	}
}
