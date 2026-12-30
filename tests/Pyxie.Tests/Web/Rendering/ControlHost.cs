using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Pyxie.Tests.Web.Rendering;

/// <summary>Starts one control on its own, with the parameters a test gives it.</summary>
internal static class ControlHost
{
	/// <summary>Renders a control as the root of the tree.</summary>
	/// <typeparam name="TControl">The control.</typeparam>
	/// <param name="parameters">The control's parameters by name.</param>
	/// <param name="browser">The script runtime the control reaches the browser through, or <see langword="null"/> for one nothing is read from.</param>
	/// <returns>The host; the caller disposes it.</returns>
	public static async Task<GateInteractiveHost> StartAsync<TControl>(IReadOnlyDictionary<string, object?> parameters, IJSRuntime? browser = null)
		where TControl : IComponent
	{
		ServiceCollection services = new();
		services.AddSingleton(browser ?? new ModuleJsRuntime());
		GateInteractiveHost host = new(services.BuildServiceProvider());
		await host.StartAsync<TControl>(parameters);

		return host;
	}

	/// <summary>Creates a callback that hands what a control reports to a test, as a parent component's handler gets it.</summary>
	/// <typeparam name="TValue">The type of what is reported.</typeparam>
	/// <param name="receive">What to do with each report.</param>
	/// <returns>The callback.</returns>
	public static EventCallback<TValue> Callback<TValue>(Action<TValue> receive)
	{
		return EventCallback.Factory.Create(receive.Target ?? receive, receive);
	}
}
