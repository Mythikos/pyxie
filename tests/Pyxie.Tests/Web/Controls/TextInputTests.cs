using Pyxie.Tests.Web.Rendering;
using Pyxie.Web.Components.Controls;

using Xunit;

namespace Pyxie.Tests.Web.Controls;

public sealed class TextInputTests
{
	// The control renders after every edit, before the components around it have handed the new text down. What it renders then goes to the browser when it is not what was typed, and moves the caret to the end and drops what was typed since.
	[Fact]
	public async Task ALine_KeepsWhatWasTypedWhileNothingHasHandedItDown()
	{
		List<string> reports = [];
		await using GateInteractiveHost host = await ControlHost.StartAsync<TextInput>(Parameters(nameof(TextInput.Value), nameof(TextInput.ValueChanged), reports));

		await host.TypeAsync(Assert.Single(await host.FindElementsAsync("input")), "Water the ferns");

		Assert.Equal("Water the ferns", Assert.Single(await host.FindElementsAsync("input")).Attribute("value"));
		Assert.Equal(["Water the ferns"], reports);
	}

	[Fact]
	public async Task Lines_KeepWhatWasTypedWhileNothingHasHandedItDown()
	{
		List<string> reports = [];
		await using GateInteractiveHost host = await ControlHost.StartAsync<MemoInput>(Parameters(nameof(MemoInput.Value), nameof(MemoInput.ValueChanged), reports));

		await host.TypeAsync(Assert.Single(await host.FindElementsAsync("textarea")), "Water the ferns");

		Assert.Equal("Water the ferns", Assert.Single(await host.FindElementsAsync("textarea")).Attribute("value"));
		Assert.Equal(["Water the ferns"], reports);
	}

	private static Dictionary<string, object?> Parameters(string value, string valueChanged, List<string> reports)
	{
		return new() { [value] = "Before", [valueChanged] = ControlHost.Callback<string>(reports.Add) };
	}
}
