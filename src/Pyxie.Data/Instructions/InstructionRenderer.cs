using System.Text;

using Pyxie.Data.Enums;
using Pyxie.Data.Limits;
using Pyxie.Data.Services.Pipeline;

namespace Pyxie.Data.Instructions;

/// <summary>Expands project Markdown using one pass over the template. Values inserted from the card or another round are always literal data.</summary>
public static class InstructionRenderer
{
	private static readonly Dictionary<string, string> s_workerExample = InstructionExample.Values(RoundKind.Work, 0);
	private static readonly Dictionary<string, string> s_reviewerExample = InstructionExample.Values(RoundKind.Review, 0);

	/// <summary>Lists the substitution tokens available to this role. A token's name is also its presence condition.</summary>
	/// <param name="kind">The work or review stage.</param>
	/// <returns>Tokens including their braces.</returns>
	public static IReadOnlyList<string> Tokens(RoundKind kind) => [.. Example(kind).Keys.Select(name => "{" + name + "}")];

	/// <summary>Checks the editor and import input against the same role vocabulary and grammar used to render a round.</summary>
	/// <param name="template">The unexpanded Markdown.</param>
	/// <param name="kind">The work or review stage.</param>
	/// <returns>An actionable error or null for a valid template.</returns>
	public static string? Validate(string? template, RoundKind kind)
	{
		return InstructionMarkup.Parse(template, Example(kind), null);
	}

	/// <summary>Renders an editor draft with representative sample data and the production renderer.</summary>
	/// <param name="template">A validated draft.</param>
	/// <param name="kind">The work or review stage.</param>
	/// <param name="scenario">Zero for the first attempt, one for a setback, two for a conflict.</param>
	/// <returns>The exact Markdown for that sample.</returns>
	public static string Preview(string template, RoundKind kind, int scenario)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(scenario);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(scenario, 2);
		Dictionary<string, string> example = Example(kind);
		return Render(template, scenario == 0 ? example : InstructionExample.Values(kind, scenario));
	}

	internal static string Render(string template, Dictionary<string, string> values)
	{
		List<(string? Name, string Value)> fragments = [];
		if (InstructionMarkup.Parse(template, values, fragments) is string error)
		{
			throw new ArgumentException(error, nameof(template));
		}

		// Reserve every authored character first. Fit card fields, then round evidence, then history, independent of where the author placed them.
		int remaining = PyxieLimits.MaxBriefingLength - fragments.Where(part => part.Name is null).Sum(part => part.Value.Length);
		int[] caps = new int[3];
		for (int priority = 0; priority < caps.Length; priority++)
		{
			int[] lengths = [.. fragments.Where(part => part.Name is not null && Priority(part.Name) == priority).Select(part => part.Value.Length)];
			caps[priority] = Allocate(lengths, remaining);
			remaining -= lengths.Sum(length => Math.Min(length, caps[priority]));
		}

		StringBuilder output = new();
		foreach ((string? name, string value) in fragments)
		{
			output.Append(name is null ? value : Fit(value, caps[Priority(name)], name));
		}

		return output.ToString();
	}

	private static Dictionary<string, string> Example(RoundKind kind)
	{
		return kind switch
		{
			RoundKind.Work => s_workerExample,
			RoundKind.Review => s_reviewerExample,
			_ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only work and review have project-editable instructions."),
		};
	}

	private static int Priority(string name)
	{
		return name switch
		{
			"HISTORY" => 2,
			"SETBACK" or "UNFINISHED_ATTEMPT" or "RESOLUTION" or "WORK_TO_REVIEW" or "CARD_WORK" or "GATE_RESULTS" or "PREVIOUS_FINDINGS" or "CONFLICT" => 1,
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

	private static string Fit(string value, int limit, string name)
	{
		if (value.Length <= limit)
		{
			return value;
		}

		if (limit < 100)
		{
			return limit == 0 ? string.Empty : ReportText.Clip(value, limit);
		}

		return name is "HISTORY" or "CARD_DESCRIPTION" ? ReportText.Truncate(value, limit) : ReportText.Excerpt(value, limit, limit / 3);
	}
}
