using System.Text.Encodings.Web;
using System.Text.RegularExpressions;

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
using Pyxie.Web.Components.Settings;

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

	[Fact]
	public async Task ChoosingTheChallengeSettingChangesBothPreviewsAndLeavesTheDraftAlone()
	{
		await using TestDatabase database = new();
		await using ServiceProvider services = SettingsTransferHost.CreateServices(database);
		await using GateInteractiveHost page = new(services);
		await page.StartAsync<Settings>();
		await SwitchRoleAsync(page, RoundKind.Challenge);
		Select<CardChallenge> select = Assert.Single(await page.FindComponentsAsync<Select<CardChallenge>>());
		Assert.Equal(CardChallenge.ChallengersChoice, select.Value);
		await page.FindOptionAsync("Challenger's choice");
		Assert.Empty(await page.FindElementsAsync("div", option => option.Text == "Never" && option.Attribute("role") == "option"));
		Assert.Equal((true, false), await PreviewedSectionsAsync(page, InstructionTemplates.Default.Challenger));

		await page.ClickAsync(await page.FindOptionAsync("Always"));

		Assert.Equal((false, true), await PreviewedSectionsAsync(page, InstructionTemplates.Default.Challenger));
		Assert.False((await page.FindButtonAsync("Save instructions")).IsClickable, "What the preview shows is no change to the draft.");

		const string draft = "{#CAN_DECLINE}- `declined`: unsaved{/CAN_DECLINE}{#MUST_CHALLENGE}This card is always challenged, unsaved{/MUST_CHALLENGE}";
		await page.RaiseComponentEventAsync<Markdown, string>(editor => editor.ValueChanged, draft);
		await page.ClickAsync(await page.FindOptionAsync("Challenger's choice"));
		Assert.Equal((true, false), await PreviewedSectionsAsync(page, draft));
		await page.ClickAsync(await page.FindOptionAsync("Always"));
		Assert.Equal((false, true), await PreviewedSectionsAsync(page, draft));
		Assert.Equal(draft, Assert.Single(await page.FindComponentsAsync<Markdown>()).Value);

		await page.RaiseComponentEventAsync<Select<CardChallenge>, CardChallenge>(choice => choice.ValueChanged, CardChallenge.Never);
		Assert.Equal((false, true), await PreviewedSectionsAsync(page, draft));
	}

	// The Markdown editor renders its own preview only when the text changes, so an open one is asked to follow what the selects say.
	[Fact]
	public async Task ChoosingTheSampleRoundOrTheChallengeSettingRefreshesTheMarkdownEditorsOwnPreview()
	{
		await using TestDatabase database = new();
		ModuleJsRuntime browser = new();
		await using ServiceProvider services = GateRenderHost.CreateServices(database, jsRuntime: browser);
		await using GateInteractiveHost page = new(services);
		await page.StartAsync<RoleInstructionEditor>(new Dictionary<string, object?> { ["Kind"] = RoundKind.Challenge, ["Template"] = "Break it", ["SavedTemplate"] = "Break it" });
		Assert.Empty(browser.CallsTo("refreshPreview"));

		await page.ClickAsync(await page.FindOptionAsync("Always"));
		Assert.Single(browser.CallsTo("refreshPreview"));

		await page.ClickAsync(await page.FindOptionAsync("After a setback"));
		Assert.Equal(2, browser.CallsTo("refreshPreview").Count);
	}

	[Theory]
	[InlineData(RoundKind.Work)]
	[InlineData(RoundKind.Review)]
	public async Task OnlyTheChallengerHasAChallengeSettingToPreview(RoundKind kind)
	{
		await using TestDatabase database = new();
		await using ServiceProvider services = SettingsTransferHost.CreateServices(database);
		await using GateInteractiveHost page = new(services);
		await page.StartAsync<Settings>();
		await SwitchRoleAsync(page, kind);

		Assert.Empty(await page.FindComponentsAsync<Select<CardChallenge>>());
		await page.FindOptionAsync("First attempt");
	}

	[Theory]
	[InlineData(RoundKind.Work, false)]
	[InlineData(RoundKind.Review, false)]
	[InlineData(RoundKind.Challenge, true)]
	public async Task TheChallengeSettingIsNamedForAScreenReaderWhereItIsShown(RoundKind kind, bool shown)
	{
		await using TestDatabase database = new();
		string html = await GateRenderHost.RenderAsync<RoleInstructionEditor>(database, new Dictionary<string, object?> { ["Kind"] = kind, ["Template"] = "Do it", ["SavedTemplate"] = "Do it" });

		Assert.Equal(shown ? 1 : 0, Regex.Count(html, "<label id=\"instruction-challenge-label\"[^>]*>Challenge</label>"));
		Assert.Equal(shown ? 1 : 0, Regex.Count(html, "<input\\b[^>]*role=\"combobox\"[^>]*aria-labelledby=\"instruction-challenge-label\""));
		Assert.Equal(shown ? 2 : 1, Regex.Count(html, "role=\"combobox\""));
	}

	// Whether the preview pane shows the section of a card whose challenger may decline, and that of one that is always challenged. The Markdown editor's own preview must show the same.
	private static async Task<(bool CanDecline, bool MustChallenge)> PreviewedSectionsAsync(GateInteractiveHost page, string draft)
	{
		const string declined = "- `declined`:";
		const string always = "This card is always challenged";
		string pane = Assert.Single(await page.FindElementsAsync("pre", pre => pre.Attribute("class") == "instruction-preview" && (pre.Text.Contains(declined, StringComparison.Ordinal) || pre.Text.Contains(always, StringComparison.Ordinal)))).Text;
		string editor = await Assert.Single(await page.FindComponentsAsync<Markdown>()).PreviewRender(draft);
		(bool, bool) shown = (pane.Contains(declined, StringComparison.Ordinal), pane.Contains(always, StringComparison.Ordinal));
		Assert.Equal(shown, (editor.Contains(HtmlEncoder.Default.Encode(declined), StringComparison.Ordinal), editor.Contains(always, StringComparison.Ordinal)));

		return shown;
	}

	private static async Task SwitchRoleAsync(GateInteractiveHost page, RoundKind kind)
	{
		await page.RaiseComponentEventAsync<RadioGroup<RoundKind>, RoundKind>(group => group.ValueChanged, kind);
	}
}
