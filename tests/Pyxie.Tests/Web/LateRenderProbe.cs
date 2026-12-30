using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Pyxie.Tests.Web;

/// <summary>A button whose every render gives it a new click handler, and which hands out a way to render it from outside, as a timer would.</summary>
public sealed class LateRenderProbe : ComponentBase
{
	/// <summary>Gets or sets what receives the function that renders the component again.</summary>
	[Parameter]
	public required Action<Func<Task>> Ready { get; set; }

	/// <summary>Gets or sets what a press of the button calls.</summary>
	[Parameter]
	public required Action Pressed { get; set; }

	/// <inheritdoc/>
	protected override void OnInitialized()
	{
		Ready(() => InvokeAsync(StateHasChanged));
	}

	/// <inheritdoc/>
	protected override void BuildRenderTree(RenderTreeBuilder builder)
	{
		object render = new();
		builder.OpenElement(0, "button");
		builder.AddAttribute(1, "onclick", EventCallback.Factory.Create(this, () =>
		{
			GC.KeepAlive(render);
			Pressed();
		}));
		builder.AddContent(2, "Press");
		builder.CloseElement();
	}
}
