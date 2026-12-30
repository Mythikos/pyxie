using System.Linq.Expressions;

using Microsoft.AspNetCore.Components;

using Pyxie.Tests.Web.Rendering;
using Pyxie.Web.Components.Controls;

using Xunit;

namespace Pyxie.Tests.Web.Controls;

public sealed class FieldTests
{
	private string Text { get; } = "text";

	[Fact]
	public async Task TheLabel_PointsAtTheFieldBesideIt()
	{
		Expression<Func<string>> binding = () => Text;
		RenderFragment content = builder =>
		{
			builder.OpenComponent<FieldLabel>(0);
			builder.CloseComponent();
			builder.OpenComponent<TextInput>(1);
			builder.AddComponentParameter(2, nameof(TextInput.Value), Text);
			builder.AddComponentParameter(3, nameof(TextInput.ValueExpression), binding);
			builder.CloseComponent();
		};
		await using GateInteractiveHost host = await ControlHost.StartAsync<Field>(new Dictionary<string, object?> { [nameof(Field.ChildContent)] = content });

		GateRenderedElement field = Assert.Single(await host.FindElementsAsync("input"));

		Assert.NotNull(field.Attribute("id"));
		Assert.Equal(field.Attribute("id"), Assert.Single(await host.FindElementsAsync("label")).Attribute("for"));
		Assert.Equal(nameof(Text), field.Attribute("name"));
	}
}
