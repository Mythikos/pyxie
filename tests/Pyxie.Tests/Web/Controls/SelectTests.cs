using Microsoft.AspNetCore.Components;

using Pyxie.Tests.Web.Rendering;
using Pyxie.Web.Components.Controls;

using Xunit;

namespace Pyxie.Tests.Web.Controls;

public sealed class SelectTests
{
	private static readonly RenderFragment s_items = builder =>
	{
		foreach (int value in new[] { 1, 2, 3 })
		{
			builder.OpenComponent<SelectItem<int>>(0);
			builder.AddComponentParameter(1, nameof(SelectItem<int>.Value), value);
			builder.AddComponentParameter(2, nameof(SelectItem<int>.ChildContent), (RenderFragment)(content =>
			{
				content.OpenElement(0, "b");
				content.AddContent(1, value);
				content.CloseElement();
			}));
			builder.CloseComponent();
		}
	};

	[Fact]
	public async Task TheClosedSelectShowsTheChosenItemOnlyAndTheListMarksIt()
	{
		await using GateInteractiveHost host = await ControlHost.StartAsync<Select<int>>(Parameters(2));

		Assert.Equal(["2", "1", "2", "3"], await ShownAsync(host));
		Assert.Equal(["false", "true", "false"], (await OptionsAsync(host)).Select(option => option.Attribute("aria-selected")));

		await host.UpdateAsync(Parameters(3));

		Assert.Equal(["3", "1", "2", "3"], await ShownAsync(host));
		Assert.Equal(["false", "false", "true"], (await OptionsAsync(host)).Select(option => option.Attribute("aria-selected")));
	}

	[Fact]
	public async Task ChoosingAnItem_ReportsItAndChoosingTheChosenOneReportsNothing()
	{
		List<int> reports = [];
		await using GateInteractiveHost host = await ControlHost.StartAsync<Select<int>>(Parameters(1, reports.Add));

		await host.ClickAsync((await OptionsAsync(host))[0]);
		Assert.Empty(reports);

		await host.ClickAsync((await OptionsAsync(host))[2]);
		Assert.Equal([3], reports);
	}

	[Fact]
	public async Task ChoosingAnItemOfADisabledSelect_ReportsNothing()
	{
		List<int> reports = [];
		await using GateInteractiveHost host = await ControlHost.StartAsync<Select<int>>(new Dictionary<string, object?>(Parameters(1, reports.Add)) { [nameof(Select<int>.Disabled)] = true });

		await host.ClickAsync((await OptionsAsync(host))[2]);

		Assert.Empty(reports);
	}

	[Fact]
	public async Task TheFieldThatTakesTheFocus_NamesItsListAndItsChosenItem()
	{
		await using GateInteractiveHost host = await ControlHost.StartAsync<Select<int>>(Parameters(2));

		GateRenderedElement field = Assert.Single(await host.FindElementsAsync("input"));

		Assert.Equal("combobox", field.Attribute("role"));
		Assert.Equal("listbox", Assert.Single(await host.FindElementsAsync("div", element => element.Attribute("id") == field.Attribute("aria-controls"))).Attribute("role"));
		Assert.Equal("ant-select-selection-item", Assert.Single(await host.FindElementsAsync("span", element => element.Attribute("id") == field.Attribute("aria-describedby"))).Attribute("class"));
	}

	private static Dictionary<string, object?> Parameters(int value, Action<int>? receive = null)
	{
		return new() { [nameof(Select<int>.Value)] = value, [nameof(Select<int>.ValueChanged)] = receive is null ? default : ControlHost.Callback(receive), [nameof(Select<int>.ChildContent)] = s_items };
	}

	// What the closed select shows, followed by the items of its list.
	private static async Task<IReadOnlyList<string>> ShownAsync(GateInteractiveHost host)
	{
		return [.. (await host.FindElementsAsync("b")).Select(element => element.Text)];
	}

	private static Task<IReadOnlyList<GateRenderedElement>> OptionsAsync(GateInteractiveHost host)
	{
		return host.FindElementsAsync("div", element => element.Attribute("role") == "option");
	}
}
