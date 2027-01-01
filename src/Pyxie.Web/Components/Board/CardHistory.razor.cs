using Microsoft.AspNetCore.Components;

using Pyxie.Data.Entities;
using Pyxie.Data.Services.ReadModels;

namespace Pyxie.Web.Components.Board;

/// <summary>A card's rounds: a summary line with counts and the rounds oldest first, each expandable to its report, proof, the files it ran without, and briefing.</summary>
public partial class CardHistory
{
	private readonly HashSet<int> _expanded = [];

	/// <summary>Gets or sets what the rounds add up to.</summary>
	[Parameter]
	public CardHistorySummary Summary { get; set; } = CardHistorySummary.Empty;

	/// <summary>Gets or sets the rounds to show, in any order.</summary>
	[Parameter]
	public IReadOnlyList<CardRound> Rounds { get; set; } = [];

	private IEnumerable<CardRound> Ordered => Rounds.OrderBy(round => round.Sequence);

	private string SummaryText => HistorySummaryText.Of(Summary);

	private static bool HasDetails(CardRound round)
	{
		return !string.IsNullOrWhiteSpace(round.Report) || round.Proof is not null || round.MediaInputs.Any(input => input.IsUnavailable) || round.Briefing is not null || round.LaunchMessage is not null;
	}

	// Two rounds can publish files of one name, so each is named with its round, as the round's own manifest and report do.
	private string UnavailableFiles(CardRound round)
	{
		return string.Join('\n', round.MediaInputs.Where(input => input.IsUnavailable).Select(input => Rounds.FirstOrDefault(producer => producer.Id == input.File.RoundId) is CardRound producer ? $"{input.File.Name} from round {producer.Sequence}" : input.File.Name));
	}

	private void Toggle(int roundId)
	{
		if (!_expanded.Remove(roundId))
		{
			_expanded.Add(roundId);
		}
	}
}
