using System.Text.RegularExpressions;

using Pyxie.Data.Limits;

namespace Pyxie.Data.Instructions;

/// <summary>Validates the template syntax and selects the literal and variable portions active for a particular round.</summary>
internal static partial class InstructionMarkup
{
	// Names in capitals between braces are reserved. Doubled braces quote those forms, shell variables and ordinary JSON braces remain literal.
	private const string Name = "[A-Z][A-Z0-9_]*";

	[GeneratedRegex(
		@"(?<literal>\$\{\{[#/]?" + Name + @"\}\})|" + // A shell or workflow expression.
		@"(?<!\$)\{(?<literal>\{[#/]?" + Name + @"\})\}|" + // A doubled brace quotes a complete template token.
		@"(?<!\$)\{(?<literal>\{[#/])(?=[A-Z])|" + // Also allow an author to quote an incomplete conditional as an example.
		@"(?<!\$)\{(?<operator>[#/]?)(?<name>" + Name + @")\}|" +
		@"(?<!\$)\{(?<malformed>[#/])(?=[A-Z])",
		RegexOptions.CultureInvariant)]
	private static partial Regex Markup();

	internal static string? Parse(string? template, Dictionary<string, InstructionValue> values, List<(string? Name, InstructionValue Value)>? fragments)
	{
		if (string.IsNullOrWhiteSpace(template))
		{
			return "Enter instructions for this role.";
		}

		if (template.Length > PyxieLimits.MaxInstructionTemplateLength)
		{
			return $"Instructions can have at most {PyxieLimits.MaxInstructionTemplateLength} characters.";
		}

		Stack<(string Name, bool ParentVisible)> blocks = new();
		bool visible = true;
		bool omitFirstSeparator = false;
		int start = 0;
		foreach (Match match in Markup().Matches(template))
		{
			(int end, int next, bool firstLine) = Bounds(template, match, start);
			omitFirstSeparator |= firstLine;
			if (visible && end > start)
			{
				if (omitFirstSeparator)
				{
					start = AfterNewline(template, start);
					omitFirstSeparator = false;
				}

				fragments?.Add((null, template[start..end]));
			}

			start = next;
			if (match.Groups["literal"].Success)
			{
				if (visible)
				{
					fragments?.Add((null, match.Groups["literal"].Value));
				}

				continue;
			}

			if (match.Groups["malformed"].Success)
			{
				return $"Invalid conditional at character {match.Index + 1}. Use {{#NAME}} and {{/NAME}}.";
			}

			string name = match.Groups["name"].Value;
			if (!values.TryGetValue(name, out InstructionValue? value))
			{
				return $"Unknown instruction token {{{name}}} at character {match.Index + 1}. Double its braces to use it literally.";
			}

			switch (match.Groups["operator"].Value)
			{
				case "#":
					blocks.Push((name, visible));
					visible = visible && !value.IsEmpty;
					break;
				case "/":
					if (!blocks.TryPop(out (string Name, bool ParentVisible) block) || block.Name != name)
					{
						return $"Unexpected closing condition {{/{name}}} at character {match.Index + 1}.";
					}

					visible = block.ParentVisible;
					break;
				default:
					if (visible)
					{
						fragments?.Add((name, value));
					}

					break;
			}
		}

		if (blocks.TryPeek(out (string Name, bool ParentVisible) open))
		{
			return $"Missing {{/{open.Name}}} for condition {{#{open.Name}}}.";
		}

		if (start < template.Length)
		{
			if (omitFirstSeparator)
			{
				start = AfterNewline(template, start);
			}

			fragments?.Add((null, template[start..]));
		}

		return null;
	}

	// A directive on its own line takes its preceding newline with it. Omitting a block leaves adjacent text with exactly the authored spacing.
	private static (int Before, int After, bool FirstLine) Bounds(string template, Match match, int start)
	{
		int next = match.Index + match.Length;
		if (match.Groups["operator"].Length == 0)
		{
			return (match.Index, next, false);
		}

		int end = match.Index;
		while (end > 0 && template[end - 1] is ' ' or '\t')
		{
			end--;
		}

		int after = next;
		while (after < template.Length && template[after] is ' ' or '\t')
		{
			after++;
		}

		if ((end > 0 && template[end - 1] is not ('\r' or '\n')) || (after < template.Length && template[after] is not ('\r' or '\n')))
		{
			return (match.Index, next, false);
		}

		if (end == 0)
		{
			return (0, after, true);
		}

		int before = end - (template[end - 1] == '\n' && end - start >= 2 && template[end - 2] == '\r' ? 2 : 1);
		return (before, after, false);
	}

	// The first visible line has no preceding separator, even when several nested or empty conditional lines led to it.
	private static int AfterNewline(string template, int start)
	{
		return template[start] switch
		{
			'\r' when start + 1 < template.Length && template[start + 1] == '\n' => start + 2,
			'\r' or '\n' => start + 1,
			_ => start,
		};
	}
}
