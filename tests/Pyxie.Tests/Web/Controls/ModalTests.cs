using Microsoft.AspNetCore.Components;

using Pyxie.Tests.Web.Rendering;
using Pyxie.Web.Components.Controls;

using Xunit;

namespace Pyxie.Tests.Web.Controls;

public sealed class ModalTests
{
	private readonly List<bool> _reports = [];
	private readonly List<bool> _byEscape = [];

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ARequestToClose_IsReportedAndTheParentHidesTheDialog(bool byEscape)
	{
		await using GateInteractiveHost host = await ControlHost.StartAsync<Modal>(Parameters(visible: true));

		await host.DismissModalAsync(await RootAsync(host), byEscape);

		Assert.Equal([byEscape], _byEscape);
		Assert.Equal([false], _reports);
		Assert.True(await host.IsModalOpenAsync(), "Only the parent hides the dialog.");

		await host.UpdateAsync(Parameters(visible: false));

		Assert.False(await host.IsModalOpenAsync());
	}

	[Fact]
	public async Task ARefusedRequestToClose_IsNotReported()
	{
		await using GateInteractiveHost host = await ControlHost.StartAsync<Modal>(Parameters(visible: true, cancel: true));

		await host.DismissModalAsync(await RootAsync(host), byEscape: true);

		Assert.Equal([true], _byEscape);
		Assert.Empty(_reports);
	}

	[Fact]
	public async Task ARequestThatArrivesOnceTheDialogIsClosed_IsIgnored()
	{
		await using GateInteractiveHost host = await ControlHost.StartAsync<Modal>(Parameters(visible: true));
		GateRenderedElement root = await RootAsync(host);
		await host.UpdateAsync(Parameters(visible: false));

		await host.DismissModalAsync(root, byEscape: true);

		Assert.Empty(_byEscape);
		Assert.Empty(_reports);
	}

	[Fact]
	public async Task TheContent_IsDrawnWhenTheDialogFirstOpensAndKeptWhenItCloses()
	{
		await using GateInteractiveHost host = await ControlHost.StartAsync<Modal>(Parameters(visible: false));
		Assert.Empty(await host.FindElementsAsync("p"));

		await host.UpdateAsync(Parameters(visible: true));
		Assert.Single(await host.FindElementsAsync("p"));

		await host.UpdateAsync(Parameters(visible: false));
		Assert.Single(await host.FindElementsAsync("p"));
	}

	private Dictionary<string, object?> Parameters(bool visible, bool cancel = false)
	{
		return new()
		{
			[nameof(Modal.Visible)] = visible,
			[nameof(Modal.VisibleChanged)] = ControlHost.Callback<bool>(_reports.Add),
			[nameof(Modal.Closing)] = ControlHost.Callback<ModalClosingEventArgs>(closing =>
			{
				_byEscape.Add(closing.ByEscape);
				closing.Cancel = cancel;
			}),
			[nameof(Modal.ChildContent)] = (RenderFragment)(builder =>
			{
				builder.OpenElement(0, "p");
				builder.CloseElement();
			}),
		};
	}

	private static async Task<GateRenderedElement> RootAsync(GateInteractiveHost host)
	{
		return Assert.Single(await host.FindElementsAsync("pyx-modal"));
	}
}
