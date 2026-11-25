using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Instructions;

namespace Pyxie.Data.Services.Pipeline;

/// <summary>Renders the complete briefing snapshot when an agent's round opens.</summary>
public static class CardBriefingBuilder
{
	/// <summary>Builds the Markdown from the selected role template and the card's finished rounds.</summary>
	/// <param name="card">The card with its category loaded and its current attempt set.</param>
	/// <param name="kind">The work, review or resolve stage.</param>
	/// <param name="sequence">The new round's sequence.</param>
	/// <param name="previousRounds">The card's finished rounds in any order.</param>
	/// <param name="targetBranch">The branch the card's work is merged into.</param>
	/// <param name="templates">The project's saved templates, or the built-in defaults.</param>
	/// <returns>The exact bounded text to store and deliver.</returns>
	public static string Build(WorkCard card, RoundKind kind, int sequence, IReadOnlyCollection<CardRound> previousRounds, string targetBranch, InstructionTemplates? templates = null)
	{
		templates ??= InstructionTemplates.Default;
		string source = kind switch
		{
			RoundKind.Work => templates.Worker,
			RoundKind.Review => templates.Reviewer,
			RoundKind.Resolve => InstructionDefaults.Resolver,
			_ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only work, review, and resolve rounds have a briefing."),
		};
		return InstructionRenderer.Render(source, InstructionContext.Create(card, kind, sequence, previousRounds, targetBranch));
	}
}
