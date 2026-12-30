using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace Pyxie.Web.Components.Controls;

/// <summary>A button, or a link drawn as one. A press is handled with the button as it is when the press arrives: a button that was disabled meanwhile does nothing, and otherwise the <see cref="Clicked"/> it has then runs.</summary>
public partial class Button : ControlBase
{
	// The button keeps its id for as long as it is on the page.
	private readonly string _id = ControlId.Next();

	/// <summary>Gets or sets what pressing the button does in the browser.</summary>
	[Parameter]
	public ButtonType Type { get; set; }

	/// <summary>Gets or sets where a <see cref="ButtonType.Link"/> leads.</summary>
	[Parameter]
	public string? To { get; set; }

	/// <summary>Gets or sets what the button is for.</summary>
	[Parameter]
	public Color Color { get; set; }

	/// <summary>Gets or sets a value indicating whether only the outline and the text carry the color.</summary>
	[Parameter]
	public bool Outline { get; set; }

	/// <summary>Gets or sets the height of the button.</summary>
	[Parameter]
	public Size Size { get; set; }

	/// <summary>Gets or sets the least width in pixels, for a button whose text changes or that lines up with others.</summary>
	[Parameter]
	public int? MinWidth { get; set; }

	/// <summary>Gets or sets a value indicating whether the button cannot be pressed.</summary>
	[Parameter]
	public bool Disabled { get; set; }

	/// <summary>Gets or sets a value indicating whether what the button started is still running.</summary>
	[Parameter]
	public bool Loading { get; set; }

	/// <summary>Gets or sets the callback raised when a person presses the button.</summary>
	[Parameter]
	public EventCallback<MouseEventArgs> Clicked { get; set; }

	/// <summary>Gets the button's element, to give it the focus.</summary>
	public ElementReference ElementRef { get; private set; }

	private string ButtonClasses => Classes("ant-btn", ColorClass, Outline || Color == Color.Default ? "ant-btn-variant-outlined" : "ant-btn-variant-solid", Size == Size.Small ? "ant-btn-sm" : null, Disabled ? "ant-btn-disabled" : null, Loading ? "ant-btn-loading" : null, Class);

	private string? Style => MinWidth is int width ? $"min-width: {width}px" : null;

	private string ColorClass => Color switch
	{
		Color.Primary => "ant-btn-color-primary",
		Color.Danger => "ant-btn-color-dangerous",
		Color.Dark => "ant-btn-dark",
		_ => "ant-btn-color-default",
	};

	private Task OnClickAsync(MouseEventArgs press)
	{
		return Disabled ? Task.CompletedTask : Clicked.InvokeAsync(press);
	}
}
