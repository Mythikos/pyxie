using Microsoft.Extensions.DependencyInjection;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Instructions;
using Pyxie.Data.Projects;
using Pyxie.Data.Services;
using Pyxie.Tests.Support;
using Pyxie.Tests.Web.Rendering;
using Pyxie.Web.Components.Controls;
using Pyxie.Web.Components.Pages;

using Xunit;

namespace Pyxie.Tests.Web;

public sealed class InstructionSettingsEditorTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact]
	public async Task SampleRoundLabelNamesTheFocusableCombobox()
	{
		await using TestDatabase database = new();
		await using ProjectPageHost host = new(database);
		host.OpenAndAnnounce();
		string html = await (await host.RenderAsync<Settings>()).HtmlAsync();
		Assert.Contains("Template fields", html, StringComparison.Ordinal);
		Assert.DoesNotContain("Launch message", html, StringComparison.OrdinalIgnoreCase);
		Assert.Matches("<label id=\"instruction-scenario-label\"[^>]*>Sample round</label>", html);
		Assert.Matches("<input\\b[^>]*role=\"combobox\"[^>]*aria-labelledby=\"instruction-scenario-label\"", html);
	}

	[Theory]
	[InlineData("One\r\nTwo\r\nThree", "One\r\nTwo!\r\nThree")]
	[InlineData("One\r\nTwo\rThree", "One\r\nTwo!\rThree")]
	public async Task BrowserEditsAndUndoPreserveImportedBriefingLineEndingsAcrossRoleChanges(string original, string expected)
	{
		await using TestDatabase database = new();
		await using ServiceProvider services = SettingsTransferHost.CreateServices(database);
		IInstructionSettingsService settings = services.GetRequiredService<IInstructionSettingsService>();
		var imported = InstructionTemplates.Default with { Reviewer = original };
		ResultAssert.Succeeded(await settings.SaveAsync(imported, 0, Token));
		await using GateInteractiveHost page = new(services);
		await page.StartAsync<Settings>();
		await SwitchRoleAsync(page, RoundKind.Review);

		await page.RaiseComponentEventAsync<Markdown, string>(editor => editor.ValueChanged, "One\nTwo!\nThree");
		await page.RaiseComponentEventAsync<Markdown, string>(editor => editor.ValueChanged, "One\nTwo\nThree");
		Assert.False((await page.FindButtonAsync("Save instructions")).IsClickable, "Undo must return to the exact saved draft, including its line endings.");

		await page.RaiseComponentEventAsync<Markdown, string>(editor => editor.ValueChanged, "One\nTwo!\nThree");
		await SwitchRoleAsync(page, RoundKind.Work);
		await page.ClickAsync(await page.FindButtonAsync("Save instructions"));

		Assert.Equal(imported with { Reviewer = expected }, (await settings.GetAsync(Token)).Templates);
	}

	[Fact]
	public async Task EveryRoleShowsItsEffectiveDefaultAndKeepsAnIndependentDraftUntilSave()
	{
		await using TestDatabase database = new();
		await using ServiceProvider services = SettingsTransferHost.CreateServices(database);
		await using GateInteractiveHost page = new(services);
		await page.StartAsync<Settings>();
		IInstructionSettingsService settings = services.GetRequiredService<IInstructionSettingsService>();
		Markdown worker = Assert.Single(await page.FindComponentsAsync<Markdown>());
		Assert.Equal(InstructionTemplates.Default.Worker.ReplaceLineEndings("\n"), worker.Value);
		Assert.Equal(["lines", "words"], worker.Status);
		await page.RaiseComponentEventAsync<Markdown, string>(editor => editor.ValueChanged, "Build {CARD_NAME}");

		await SwitchRoleAsync(page, RoundKind.Review);
		Assert.Equal(InstructionTemplates.Default.Reviewer.ReplaceLineEndings("\n"), Assert.Single(await page.FindComponentsAsync<Markdown>()).Value);
		const string reviewer = "Inspect <img src='test'> {CARD_NAME}";
		await page.RaiseComponentEventAsync<Markdown, string>(editor => editor.ValueChanged, reviewer);
		Markdown markdown = Assert.Single(await page.FindComponentsAsync<Markdown>());
		Assert.DoesNotContain("<img", await markdown.PreviewRender(reviewer), StringComparison.Ordinal);
		Assert.Contains("&lt;img", await markdown.PreviewRender(reviewer), StringComparison.Ordinal);

		await SwitchRoleAsync(page, RoundKind.Challenge);
		Assert.Equal(InstructionTemplates.Default.Challenger.ReplaceLineEndings("\n"), Assert.Single(await page.FindComponentsAsync<Markdown>()).Value);
		Assert.False((await page.FindButtonAsync("Restore default")).IsClickable, "The challenger's text is still the default one.");
		const string challenger = "Break {CARD_NAME}";
		await page.RaiseComponentEventAsync<Markdown, string>(editor => editor.ValueChanged, challenger);

		await SwitchRoleAsync(page, RoundKind.Work);
		Assert.Equal("Build {CARD_NAME}", Assert.Single(await page.FindComponentsAsync<Markdown>()).Value);
		await page.ClickAsync(await page.FindButtonAsync("Restore default"));
		Assert.Equal(0, (await settings.GetAsync(Token)).Version);
		await page.ClickAsync(await page.FindButtonAsync("Save instructions"));

		InstructionSettings stored = await settings.GetAsync(Token);
		Assert.Equal(1, stored.Version);
		Assert.Equal(InstructionTemplates.Default with { Reviewer = reviewer, Challenger = challenger }, stored.Templates);
	}

	[Fact]
	public async Task RestoringTheChallengersDefaultLeavesTheOtherDraftsAlone()
	{
		await using TestDatabase database = new();
		await using ServiceProvider services = SettingsTransferHost.CreateServices(database);
		IInstructionSettingsService settings = services.GetRequiredService<IInstructionSettingsService>();
		var saved = new InstructionTemplates("Build it", "Check it", "Break it");
		ResultAssert.Succeeded(await settings.SaveAsync(saved, 0, Token));
		await using GateInteractiveHost page = new(services);
		await page.StartAsync<Settings>();
		await SwitchRoleAsync(page, RoundKind.Challenge);

		await page.ClickAsync(await page.FindButtonAsync("Restore default"));
		await page.ClickAsync(await page.FindButtonAsync("Save instructions"));

		Assert.Equal(saved with { Challenger = InstructionTemplates.Default.Challenger }, (await settings.GetAsync(Token)).Templates);
	}

	[Theory]
	[InlineData(RoundKind.Work, "Worker")]
	[InlineData(RoundKind.Review, "Reviewer")]
	[InlineData(RoundKind.Challenge, "Challenger")]
	public async Task BlankBriefingKeepsTheDraftAndIdentifiesTheRole(RoundKind kind, string role)
	{
		await using TestDatabase database = new();
		await using ServiceProvider services = SettingsTransferHost.CreateServices(database);
		await using GateInteractiveHost page = new(services);
		await page.StartAsync<Settings>();
		await SwitchRoleAsync(page, kind);
		await page.RaiseComponentEventAsync<Markdown, string>(editor => editor.ValueChanged, "  ");
		await page.ClickAsync(await page.FindButtonAsync("Save instructions"));

		Assert.Equal("  ", Assert.Single(await page.FindComponentsAsync<Markdown>()).Value);
		Assert.Contains(await page.AlertsAsync(), alert => alert.Contains(role, StringComparison.Ordinal));
		Assert.Equal(0, (await services.GetRequiredService<IInstructionSettingsService>().GetAsync(Token)).Version);
	}

	[Fact]
	public async Task AnotherTabCanSaveWhileADirtyDraftSurvivesUntilExplicitReload()
	{
		await using TestDatabase database = new();
		await using ServiceProvider services = SettingsTransferHost.CreateServices(database);
		await using GateInteractiveHost first = new(services);
		await using GateInteractiveHost second = new(services);
		await first.StartAsync<Settings>();
		await second.StartAsync<Settings>();
		await second.RaiseComponentEventAsync<Markdown, string>(editor => editor.ValueChanged, "Unsaved");
		await first.RaiseComponentEventAsync<Markdown, string>(editor => editor.ValueChanged, "Already saved");
		await first.ClickAsync(await first.FindButtonAsync("Save instructions"));

		Assert.Empty(await first.FindElementsAsync("button", button => button.Text == "Reload Instructions"));
		Assert.Equal("Unsaved", Assert.Single(await second.FindComponentsAsync<Markdown>()).Value);
		await second.ClickAsync(await second.FindButtonAsync("Save instructions"));
		Assert.Contains(await second.AlertsAsync(), message => message.Contains("changed", StringComparison.OrdinalIgnoreCase));
		await second.ClickAsync(await second.FindButtonAsync("Reload Instructions"));

		Assert.Equal("Already saved", Assert.Single(await second.FindComponentsAsync<Markdown>()).Value);
		Assert.Equal(1, (await services.GetRequiredService<IInstructionSettingsService>().GetAsync(Token)).Version);
	}

	[Fact]
	public async Task ADelayedSaveCannotReplaceAnotherProjectsInstructions()
	{
		await using TestDatabase database = new();
		await using ServiceProvider services = SettingsTransferHost.CreateServices(database);
		await using GateInteractiveHost page = new(services);
		await page.StartAsync<Settings>();
		await page.RaiseComponentEventAsync<Markdown, string>(editor => editor.ValueChanged, "Only for the first project");
		GateRenderedElement save = await page.FindButtonAsync("Save instructions");
		services.GetRequiredService<OpenProject>().Set(new Project { Id = SettingsTransferHost.Project.Id + 1, Name = "Other", Folder = "other" });
		await page.ClickAsync(save);

		Assert.Equal(0, (await services.GetRequiredService<IInstructionSettingsService>().GetAsync(Token)).Version);
		Assert.Contains(await page.AlertsAsync(), message => message.Contains("project", StringComparison.OrdinalIgnoreCase));
	}

	private static async Task SwitchRoleAsync(GateInteractiveHost page, RoundKind kind)
	{
		await page.RaiseComponentEventAsync<RadioGroup<RoundKind>, RoundKind>(group => group.ValueChanged, kind);
	}
}
