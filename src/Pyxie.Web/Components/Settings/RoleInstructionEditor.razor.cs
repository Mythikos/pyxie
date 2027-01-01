using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Components;

using Pyxie.Data.Enums;
using Pyxie.Data.Instructions;
using Pyxie.Web.Components.Controls;
using Pyxie.Web.Components.Settings.Models;

namespace Pyxie.Web.Components.Settings;

/// <summary>Edits a role's briefing and previews it using the pipeline's renderer.</summary>
public partial class RoleInstructionEditor
{
	private static readonly string[] s_counts = ["lines", "words"];

	// The settings a challenged card can have.
	private static readonly CardChallenge[] s_challenges = [CardChallenge.ChallengersChoice, CardChallenge.Always];

	private Markdown? _markdown;
	private int _scenario;
	private CardChallenge _challenge = CardChallenge.ChallengersChoice;

	/// <summary>Gets or sets the round whose briefing is edited: work, review, or challenge.</summary>
	[Parameter, EditorRequired]
	public RoundKind Kind { get; set; }

	/// <summary>Gets or sets the briefing template draft.</summary>
	[Parameter, EditorRequired]
	public required string Template { get; set; }

	/// <summary>Gets or sets the saved briefing whose exact line endings are restored on undo.</summary>
	[Parameter, EditorRequired]
	public required string SavedTemplate { get; set; }

	/// <summary>Gets or sets the callback that keeps edits in the project's draft.</summary>
	[Parameter]
	public EventCallback<string> TemplateChanged { get; set; }

	private string RoleLabel => Kind switch
	{
		RoundKind.Work => "Worker instructions",
		RoundKind.Review => "Reviewer instructions",
		RoundKind.Challenge => "Challenger instructions",
		_ => throw new InvalidOperationException($"{Kind} rounds have no instructions to edit."),
	};

	private Task OnTemplateEditedAsync(string text) => TemplateChanged.InvokeAsync(InstructionEditorText.ApplyEdit(Template, SavedTemplate, text));

	private async Task SelectScenarioAsync(int scenario)
	{
		if (scenario is >= 0 and <= 2)
		{
			_scenario = scenario;
			await RefreshMarkdownPreviewAsync();
		}
	}

	private async Task SelectChallengeAsync(CardChallenge challenge)
	{
		if (s_challenges.Contains(challenge))
		{
			_challenge = challenge;
			await RefreshMarkdownPreviewAsync();
		}
	}

	// The preview pane is drawn again with the component; the Markdown editor's own preview only follows its text.
	private Task RefreshMarkdownPreviewAsync() => _markdown?.RefreshPreviewAsync() ?? Task.CompletedTask;

	// EasyMDE also offers preview via keyboard shortcuts and inserts that callback's result as HTML.
	// Instructions are source text, including any literal HTML and image URLs the author writes.
	private Task<string> SafePreviewAsync(string template)
	{
		string source = InstructionEditorText.ApplyEdit(Template, SavedTemplate, template);
		string text = InstructionRenderer.Validate(source, Kind) ?? InstructionRenderer.Preview(source, Kind, _scenario, _challenge);
		return Task.FromResult($"<pre>{HtmlEncoder.Default.Encode(text)}</pre>");
	}
}
