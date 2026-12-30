using Pyxie.Tests.Web.Rendering;
using Pyxie.Web.Components.Controls;

using Xunit;

namespace Pyxie.Tests.Web.Controls;

public sealed class NumericPickerTests
{
	private readonly List<int> _reports = [];

	[Theory]
	[InlineData("55", new[] { 55, 10 }, "10")]
	[InlineData("0", new[] { 0, 1 }, "1")]
	[InlineData("7", new[] { 7 }, "7")]
	[InlineData("", new[] { 1 }, "1")]
	[InlineData("99999999999", new[] { 10 }, "10")]
	[InlineData("99999999999999999999999", new[] { 10 }, "10")]
	public async Task Typing_ReportsTheNumberAndLeavingTheFieldBringsItIntoRange(string typed, int[] reports, string shown)
	{
		await using GateInteractiveHost host = await StartAsync(5);

		await host.TypeAsync(await FieldAsync(host), typed);
		Assert.Equal(typed, (await FieldAsync(host)).Attribute("value"));
		await host.LeaveAsync(await FieldAsync(host));

		Assert.Equal(reports, _reports);
		Assert.Equal(shown, (await FieldAsync(host)).Attribute("value"));
	}

	[Theory]
	[InlineData(5, "Increase value", new[] { 6 })]
	[InlineData(5, "Decrease value", new[] { 4 })]
	[InlineData(10, "Increase value", new int[0])]
	[InlineData(1, "Decrease value", new int[0])]
	public async Task AnArrow_StepsByOneWithinTheRange(int value, string arrow, int[] reports)
	{
		await using GateInteractiveHost host = await StartAsync(value);

		await host.ClickAsync(Assert.Single(await host.FindElementsAsync("span", element => element.Attribute("aria-label") == arrow)));

		Assert.Equal(reports, _reports);
	}

	[Fact]
	public async Task AValueSetByTheParent_ReplacesWhatWasTyped()
	{
		await using GateInteractiveHost host = await StartAsync(5);
		await host.TypeAsync(await FieldAsync(host), string.Empty);

		await host.UpdateAsync(Parameters(8));

		Assert.Equal("8", (await FieldAsync(host)).Attribute("value"));
	}

	private Task<GateInteractiveHost> StartAsync(int value)
	{
		return ControlHost.StartAsync<NumericPicker>(Parameters(value));
	}

	// The parent keeps no report, as one that has not rendered yet, so the field alone decides what it shows.
	private Dictionary<string, object?> Parameters(int value)
	{
		return new() { [nameof(NumericPicker.Value)] = value, [nameof(NumericPicker.ValueChanged)] = ControlHost.Callback<int>(_reports.Add), [nameof(NumericPicker.Min)] = 1, [nameof(NumericPicker.Max)] = 10 };
	}

	private static async Task<GateRenderedElement> FieldAsync(GateInteractiveHost host)
	{
		return Assert.Single(await host.FindElementsAsync("input"));
	}
}
