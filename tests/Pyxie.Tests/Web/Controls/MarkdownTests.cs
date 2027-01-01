using Microsoft.JSInterop;

using Pyxie.Tests.Web.Rendering;
using Pyxie.Web.Components.Controls;

using Xunit;

namespace Pyxie.Tests.Web.Controls;

public sealed class MarkdownTests
{
	private readonly ModuleJsRuntime _browser = new();
	private readonly List<string> _reports = [];

	[Fact]
	public async Task EditsThatComeBackWhileThePersonTypesOn_AreNotSentToTheBrowser()
	{
		await using GateInteractiveHost host = await ControlHost.StartAsync<Markdown>(Parameters("a"), _browser);
		Markdown editor = Editor();
		await host.Dispatcher.InvokeAsync(async () =>
		{
			await editor.EditedAsync("ab");
			await editor.EditedAsync("abc");
			await editor.EditedAsync("abcd");
		});

		await host.UpdateAsync(Parameters("ab"));
		await host.UpdateAsync(Parameters("abcd"));

		Assert.Equal(["ab", "abc", "abcd"], _reports);
		Assert.Empty(_browser.CallsTo("setValue"));
	}

	[Fact]
	public async Task AValueChangedByThePage_IsSentToTheBrowserOnce()
	{
		await using GateInteractiveHost host = await ControlHost.StartAsync<Markdown>(Parameters("saved"), _browser);
		Markdown editor = Editor();
		await host.Dispatcher.InvokeAsync(() => editor.EditedAsync("edited"));
		await host.UpdateAsync(Parameters("edited"));

		await host.UpdateAsync(Parameters("saved"));
		await host.UpdateAsync(Parameters("saved"));

		Assert.Equal(["saved"], _browser.CallsTo("setValue").Select(arguments => arguments[0]));
	}

	[Fact]
	public async Task LeavingThePage_DisposesTheEditorInTheBrowser()
	{
		await using GateInteractiveHost host = await ControlHost.StartAsync<Markdown>(Parameters("a"), _browser);
		Markdown editor = Editor();

		await host.Dispatcher.InvokeAsync(async () => await editor.DisposeAsync());

		Assert.Single(_browser.CallsTo("create"));
		Assert.Single(_browser.CallsTo("dispose"));
	}

	[Fact]
	public async Task RefreshingThePreview_AsksTheBrowserForItOnceTheEditorIsThere()
	{
		await using GateInteractiveHost host = await ControlHost.StartAsync<Markdown>(Parameters("a"), _browser);
		Markdown editor = Editor();

		await host.Dispatcher.InvokeAsync(editor.RefreshPreviewAsync);

		Assert.Single(_browser.CallsTo("refreshPreview"));
		Assert.Empty(_browser.CallsTo("setValue"));
	}

	// The component, as the browser was given it to report to.
	private Markdown Editor()
	{
		return Assert.IsType<DotNetObjectReference<Markdown>>(Assert.Single(_browser.CallsTo("create"))[1]).Value;
	}

	private Dictionary<string, object?> Parameters(string value)
	{
		return new() { [nameof(Markdown.Value)] = value, [nameof(Markdown.ValueChanged)] = ControlHost.Callback<string>(_reports.Add), [nameof(Markdown.PreviewRender)] = (Func<string, Task<string>>)Task.FromResult };
	}
}
