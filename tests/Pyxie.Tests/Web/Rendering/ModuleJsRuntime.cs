using System.Collections.Concurrent;

using Microsoft.JSInterop;

namespace Pyxie.Tests.Web.Rendering;

/// <summary>A script runtime that does nothing and remembers every call, including the calls to the script modules and objects it hands out, each of which is this runtime again.</summary>
internal sealed class ModuleJsRuntime : IJSRuntime, IJSObjectReference
{
	private readonly ConcurrentQueue<(string Identifier, object?[] Arguments)> _calls = new();

	/// <summary>Gets the arguments of every call made to a function so far, in order.</summary>
	/// <param name="identifier">The function.</param>
	/// <returns>The arguments of each call.</returns>
	public IReadOnlyList<object?[]> CallsTo(string identifier)
	{
		return [.. _calls.Where(call => call.Identifier == identifier).Select(call => call.Arguments)];
	}

	/// <inheritdoc/>
	public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
	{
		_calls.Enqueue((identifier, args ?? []));

		return typeof(TValue) == typeof(IJSObjectReference) ? new ValueTask<TValue>((TValue)(object)this) : default;
	}

	/// <inheritdoc/>
	public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
	{
		return InvokeAsync<TValue>(identifier, args);
	}

	/// <inheritdoc/>
	public ValueTask DisposeAsync()
	{
		return ValueTask.CompletedTask;
	}
}
