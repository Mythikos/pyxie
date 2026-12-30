using Microsoft.AspNetCore.Components.Web;

using Pyxie.Tests.Web.Rendering;
using Pyxie.Web.Components.Controls;

using Xunit;

namespace Pyxie.Tests.Web.Controls;

public sealed class ButtonTests
{
	[Fact]
	public async Task APressThatArrivesOnceTheButtonIsDisabled_DoesNothing()
	{
		int presses = 0;
		Dictionary<string, object?> parameters = new() { [nameof(Button.Clicked)] = ControlHost.Callback<MouseEventArgs>(_ => presses++) };
		await using GateInteractiveHost host = await ControlHost.StartAsync<Button>(parameters);
		GateRenderedElement button = Assert.Single(await host.FindElementsAsync("button"));
		await host.ClickAsync(button);

		await host.UpdateAsync(new Dictionary<string, object?>(parameters) { [nameof(Button.Disabled)] = true });
		await host.ClickAsync(button);

		Assert.Equal(1, presses);
	}

	[Fact]
	public async Task TheButtonKeepsItsIdWhenItChanges()
	{
		await using GateInteractiveHost host = await ControlHost.StartAsync<Button>(new Dictionary<string, object?>());
		string? id = Assert.Single(await host.FindElementsAsync("button")).Attribute("id");

		await host.UpdateAsync(new Dictionary<string, object?> { [nameof(Button.Loading)] = true, [nameof(Button.Color)] = Color.Danger });

		Assert.NotNull(id);
		Assert.Equal(id, Assert.Single(await host.FindElementsAsync("button")).Attribute("id"));
	}
}
