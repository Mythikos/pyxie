using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Pyxie.Tests.Web;

/// <summary>The host that stands in for a browser takes a press the way a browser does.</summary>
public sealed class GateInteractiveHostTests
{
	[Fact]
	public async Task ClickAsync_WhenTheComponentRenderedOnItsOwnAfterTheButtonWasRead_ReachesTheButton()
	{
		Func<Task>? render = null;
		int presses = 0;
		await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
		await using GateInteractiveHost host = new(services);
		await host.StartAsync<LateRenderProbe>(new Dictionary<string, object?>
		{
			[nameof(LateRenderProbe.Ready)] = (Action<Func<Task>>)(again => render = again),
			[nameof(LateRenderProbe.Pressed)] = (Action)(() => presses++),
		});
		GateRenderedElement button = await host.FindButtonAsync("Press");
		Assert.NotNull(render);

		await render();
		await render();
		await host.ClickAsync(button);
		await host.ClickAsync(await host.FindButtonAsync("Press"));

		Assert.Equal(2, presses);
	}
}
