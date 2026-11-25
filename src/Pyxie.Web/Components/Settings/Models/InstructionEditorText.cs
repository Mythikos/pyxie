using System.Text.RegularExpressions;

namespace Pyxie.Web.Components.Settings.Models;

/// <summary>Maps a browser editor's LF-only view back onto the exact project text. HTML textareas and CodeMirror both collapse CRLF and CR.</summary>
internal static partial class InstructionEditorText
{
	internal static string ForBrowser(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

	internal static string ApplyEdit(string current, string saved, string value)
	{
		string before = ForBrowser(current);
		if (value == before)
		{
			return current;
		}

		if (value == ForBrowser(saved))
		{
			return saved;
		}

		if (!current.Contains('\r') && (current.Contains('\n') || !saved.Contains('\r')))
		{
			return value;
		}

		int prefix = before.AsSpan().CommonPrefixLength(value);
		int suffix = 0;
		while (suffix < Math.Min(value.Length, before.Length) - prefix && value[^(suffix + 1)] == before[^(suffix + 1)])
		{
			suffix++;
		}

		int rawStart = SourceOffset(current, prefix);
		int rawEnd = SourceOffset(current, before.Length - suffix);
		string replacement = value[prefix..(value.Length - suffix)];
		if (replacement.Contains('\n'))
		{
			// Keep existing separators in the replaced range in order. An added line uses the
			// nearest following separator, then the previous line's, then the saved convention.
			MatchCollection endings = LineBreak().Matches(current);
			string fallback = endings.FirstOrDefault(match => match.Index >= rawEnd)?.Value
				?? endings.LastOrDefault()?.Value ?? LineBreak().Matches(saved).FirstOrDefault()?.Value ?? "\n";
			using IEnumerator<Match> replaced = endings.Where(match => match.Index >= rawStart && match.Index < rawEnd).GetEnumerator();
			replacement = LineBreak().Replace(replacement, _ => replaced.MoveNext() ? replaced.Current.Value : fallback);
		}

		return string.Concat(current.AsSpan(0, rawStart), replacement, current.AsSpan(rawEnd));
	}

	private static int SourceOffset(string text, int browserOffset)
	{
		int source = 0;
		for (int index = 0; index < browserOffset; index++)
		{
			source += text.AsSpan(source).StartsWith("\r\n", StringComparison.Ordinal) ? 2 : 1;
		}

		return source;
	}

	[GeneratedRegex(@"\r\n|[\r\n]", RegexOptions.CultureInvariant)]
	private static partial Regex LineBreak();
}
