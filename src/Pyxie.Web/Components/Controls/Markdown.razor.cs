using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Pyxie.Web.Components.Controls;

/// <summary>A Markdown source editor: EasyMDE, which <c>markdown.js</c> sets up in the browser. It reports the whole text on every edit.</summary>
public partial class Markdown : ControlBase, IAsyncDisposable
{
	private ElementReference _element;
	private IJSObjectReference? _module;
	private IJSObjectReference? _editor;
	private DotNetObjectReference<Markdown>? _receiver;

	// The edits Value does not show yet, oldest first. A change of Value to one of them is that edit coming back, while the person may have typed on; sending it to the browser would take back what they typed. Any other change is made here and is sent.
	private readonly Queue<string> _unseenEdits = new();
	private string? _shown;
	private bool _changedHere;
	private bool _disposed;

	/// <summary>Gets or sets the text.</summary>
	[Parameter]
	public string Value { get; set; } = string.Empty;

	/// <summary>Gets or sets the callback raised with the text after every edit.</summary>
	[Parameter]
	public EventCallback<string> ValueChanged { get; set; }

	/// <summary>Gets or sets the counts below the text, such as <c>lines</c> and <c>words</c>.</summary>
	[Parameter]
	public string[] Status { get; set; } = [];

	/// <summary>Gets or sets the height at which the text scrolls, as a CSS length.</summary>
	[Parameter]
	public string? MaxHeight { get; set; }

	/// <summary>Gets or sets what the preview shows for a text, as HTML that is safe to insert.</summary>
	[Parameter]
	[EditorRequired]
	public required Func<string, Task<string>> PreviewRender { get; set; }

	/// <summary>Gets or sets the JavaScript runtime, supplied by the framework.</summary>
	[Inject]
	public required IJSRuntime JavaScript { get; set; }

	/// <summary>Renders the preview again when the person has it open, for when <see cref="PreviewRender"/> gives something else for the same text.</summary>
	/// <returns>A task that completes when the browser has been told.</returns>
	public async Task RefreshPreviewAsync()
	{
		if (_editor is not null)
		{
			await _editor.InvokeVoidAsync("refreshPreview");
		}
	}

	/// <summary>Takes the text after an edit, reported by the browser.</summary>
	/// <param name="value">The text.</param>
	/// <returns>A task that completes when the callback has run.</returns>
	[JSInvokable]
	public Task EditedAsync(string value)
	{
		_unseenEdits.Enqueue(value);

		return ValueChanged.InvokeAsync(value);
	}

	/// <summary>Renders the preview the browser asked for.</summary>
	/// <param name="value">The text.</param>
	/// <returns>The preview's HTML.</returns>
	[JSInvokable]
	public Task<string> RenderPreviewAsync(string value)
	{
		return PreviewRender(value);
	}

	/// <inheritdoc/>
	public async ValueTask DisposeAsync()
	{
		_disposed = true;
		GC.SuppressFinalize(this);
		try
		{
			if (_editor is not null)
			{
				await _editor.InvokeVoidAsync("dispose");
				await _editor.DisposeAsync();
			}

			if (_module is not null)
			{
				await _module.DisposeAsync();
			}
		}
		catch (JSDisconnectedException)
		{
		}
		finally
		{
			_receiver?.Dispose();
		}
	}

	/// <inheritdoc/>
	protected override void OnParametersSet()
	{
		if (Value == _shown)
		{
			return;
		}

		_shown = Value;
		_changedHere = !_unseenEdits.Contains(Value);
		if (_changedHere)
		{
			_unseenEdits.Clear();
			return;
		}

		while (_unseenEdits.Dequeue() != Value)
		{
		}
	}

	/// <inheritdoc/>
	protected override async Task OnAfterRenderAsync(bool firstRender)
	{
		if (firstRender)
		{
			_module = await JavaScript.InvokeAsync<IJSObjectReference>("import", "./markdown.js");
			if (_disposed)
			{
				await _module.DisposeAsync();
				return;
			}

			_receiver = DotNetObjectReference.Create(this);
			_changedHere = false;
			IJSObjectReference editor = await _module.InvokeAsync<IJSObjectReference>("create", _element, _receiver, new { value = Value, status = Status, maxHeight = MaxHeight });
			if (_disposed)
			{
				await editor.InvokeVoidAsync("dispose");
				await editor.DisposeAsync();
				return;
			}

			_editor = editor;
		}

		if (_editor is not null && _changedHere)
		{
			_changedHere = false;
			await _editor.InvokeVoidAsync("setValue", Value);
		}
	}
}
