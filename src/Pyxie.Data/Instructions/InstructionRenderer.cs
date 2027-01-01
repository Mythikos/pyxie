using System.Text;

using Pyxie.Data.Enums;
using Pyxie.Data.Limits;
using Pyxie.Data.Services.Pipeline;

namespace Pyxie.Data.Instructions;

/// <summary>Expands project Markdown using one pass over the template. Values inserted from the card or another round are always literal data.</summary>
public static class InstructionRenderer
{
	private static readonly Dictionary<string, InstructionValue> s_workerExample = InstructionExample.Values(RoundKind.Work, 0, CardChallenge.ChallengersChoice);
	private static readonly Dictionary<string, InstructionValue> s_reviewerExample = InstructionExample.Values(RoundKind.Review, 0, CardChallenge.ChallengersChoice);
	private static readonly Dictionary<string, InstructionValue> s_challengerExample = InstructionExample.Values(RoundKind.Challenge, 0, CardChallenge.ChallengersChoice);

	/// <summary>Lists the substitution tokens available to this role. A token's name is also its presence condition.</summary>
	/// <param name="kind">The work, review, or challenge stage.</param>
	/// <returns>Tokens including their braces.</returns>
	public static IReadOnlyList<string> Tokens(RoundKind kind) => [.. Example(kind).Keys.Select(name => "{" + name + "}")];

	/// <summary>Checks the editor and import input against the same role vocabulary and grammar used to render a round.</summary>
	/// <param name="template">The unexpanded Markdown.</param>
	/// <param name="kind">The work, review, or challenge stage.</param>
	/// <returns>An actionable error or null for a valid template.</returns>
	public static string? Validate(string? template, RoundKind kind)
	{
		return InstructionMarkup.Parse(template, Example(kind), null);
	}

	/// <summary>Renders an editor draft with representative sample data and the production renderer.</summary>
	/// <param name="template">A validated draft.</param>
	/// <param name="kind">The work, review, or challenge stage.</param>
	/// <param name="scenario">Zero for the first attempt, one for a setback, two for a conflict.</param>
	/// <param name="challenge">The sample card's challenge setting, which only a challenge round depends on. A card that is never challenged has no such round.</param>
	/// <returns>The exact Markdown for that sample.</returns>
	public static string Preview(string template, RoundKind kind, int scenario, CardChallenge challenge)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(scenario);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(scenario, 2);
		if (kind == RoundKind.Challenge && challenge is not (CardChallenge.ChallengersChoice or CardChallenge.Always))
		{
			throw new ArgumentOutOfRangeException(nameof(challenge), challenge, "A card with this setting has no challenge round.");
		}

		Dictionary<string, InstructionValue> example = Example(kind);
		return Render(template, scenario == 0 && challenge == CardChallenge.ChallengersChoice ? example : InstructionExample.Values(kind, scenario, challenge));
	}

	internal static string Render(string template, Dictionary<string, InstructionValue> values)
	{
		List<(string? Name, InstructionValue Value)> fragments = [];
		if (InstructionMarkup.Parse(template, values, fragments) is string error)
		{
			throw new ArgumentException(error, nameof(template));
		}

		// Reserve every authored character first. Fit card fields, then round evidence, then history, independent of where the author placed them. Every quoted round gets the same share, whether it has a token to itself or not.
		int remaining = PyxieLimits.MaxBriefingLength - fragments.Sum(fragment => fragment.Value.SeparatorLength + (fragment.Name is null ? fragment.Value.Parts.Sum(part => part.Length) : 0));
		int[] caps = new int[3];
		for (int priority = 0; priority < caps.Length; priority++)
		{
			int[] lengths = [.. fragments.Where(fragment => fragment.Name is not null && Priority(fragment.Name) == priority).SelectMany(fragment => fragment.Value.Parts).Select(part => part.Length)];
			caps[priority] = Allocate(lengths, remaining);
			remaining -= lengths.Sum(length => Math.Min(length, caps[priority]));
		}

		StringBuilder output = new();
		foreach ((string? name, InstructionValue value) in fragments)
		{
			output.AppendJoin(InstructionValue.Separator, name is null ? value.Parts.Select(part => part.Text) : value.Parts.Select(part => Fit(part, caps[Priority(name)], name)));
		}

		return output.ToString();
	}

	private static Dictionary<string, InstructionValue> Example(RoundKind kind)
	{
		return kind switch
		{
			RoundKind.Work => s_workerExample,
			RoundKind.Review => s_reviewerExample,
			RoundKind.Challenge => s_challengerExample,
			_ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only work, review, and challenge rounds have project-editable instructions."),
		};
	}

	private static int Priority(string name)
	{
		return name switch
		{
			"HISTORY" => 2,
			"SETBACK" or "UNFINISHED_ATTEMPT" or "RESOLUTION" or "WORK_TO_REVIEW" or "CARD_WORK" or "GATE_RESULTS" or "PREVIOUS_FINDINGS" or "CONFLICT" or "FINDING" or "PREVIOUS_CHALLENGES" => 1,
			_ => 0,
		};
	}

	// Cap long values fairly: short fields retain their full text and repeated tokens cannot multiply an unbounded value.
	private static int Allocate(int[] lengths, int remaining)
	{
		if (lengths.Length == 0 || remaining == 0)
		{
			return 0;
		}

		int low = 0;
		int high = Math.Min(lengths.Max(), remaining);
		if (lengths.Sum(length => (long)length) <= remaining)
		{
			return high;
		}

		while (low < high)
		{
			int middle = low + ((high - low + 1) / 2);
			if (lengths.Sum(length => (long)Math.Min(length, middle)) <= remaining)
			{
				low = middle;
			}
			else
			{
				high = middle - 1;
			}
		}

		return low;
	}

	private static string Fit(InstructionPart part, int limit, string name)
	{
		if (part.Length <= limit)
		{
			return part.ToString();
		}

		if (limit < 100)
		{
			return limit == 0 ? string.Empty : ReportText.Clip(part.ToString(), limit);
		}

		return name is "HISTORY" or "CARD_DESCRIPTION" ? ReportText.Truncate(part.ToString(), limit) : part.Shorten(limit).ToString();
	}
}
