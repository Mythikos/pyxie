namespace Pyxie.Runtime.Workspaces;

/// <summary>Recognizes the lines git writes around the sides of a conflict. A marker is a run of one sign, which is <c>&lt;</c>, <c>|</c>, <c>=</c>, or <c>&gt;</c>, and then the end of the line or, after any sign but <c>=</c>, a space and a name. Text can have such lines too, so how long the run is decides whether git wrote one (see <see cref="MergeMarkers"/>).</summary>
public static class ConflictMarkers
{
	/// <summary>How many signs a marker has unless something asks git for another length.</summary>
	public const int Length = 7;

	/// <summary>Counts the signs of a line that has the form of a marker.</summary>
	/// <param name="line">The line, without its line break.</param>
	/// <returns>The length of the run of signs, or 0 when the line has another form.</returns>
	public static int LengthOf(string line)
	{
		if (line.Length == 0 || line[0] is not ('<' or '|' or '=' or '>'))
		{
			return 0;
		}

		int length = line.AsSpan().IndexOfAnyExcept(line[0]);
		if (length < 0)
		{
			return line.Length;
		}

		return line[0] != '=' && line[length] == ' ' ? length : 0;
	}

	/// <summary>Determines whether a line has the form of the marker between the sides of a conflict, which is also how a heading is underlined.</summary>
	/// <param name="line">The line, without its line break.</param>
	/// <returns><see langword="true"/> for a line of nothing but <c>=</c>.</returns>
	public static bool IsSeparator(string line)
	{
		return line.StartsWith('=') && LengthOf(line) > 0;
	}

	/// <summary>Finds the conflicts that stand in a file as git writes them: a line that opens one and names a side, one that separates the sides, and one that closes it and names the other, all with the same number of signs.</summary>
	/// <param name="lines">The file's lines, without their line breaks.</param>
	/// <returns>The opening and the closing line of each, by their index from 0. A conflict whose sides have a line like a closing one is found once for each.</returns>
	public static IReadOnlyList<(int Open, int Close)> FindConflicts(IReadOnlyList<string> lines)
	{
		List<(int Open, int Close)> found = [];
		Dictionary<int, (int Open, bool IsSeparated)> opened = [];
		for (int index = 0; index < lines.Count; index++)
		{
			string line = lines[index];
			int length = LengthOf(line);
			if (length == 0)
			{
				continue;
			}

			bool isNamed = line.Length > length + 1;
			if (line[0] == '<' && isNamed)
			{
				opened[length] = (index, false);
			}
			else if (opened.TryGetValue(length, out (int Open, bool IsSeparated) conflict))
			{
				if (line[0] == '=')
				{
					opened[length] = conflict with { IsSeparated = true };
				}
				else if (line[0] == '>' && isNamed && conflict.IsSeparated)
				{
					found.Add((conflict.Open, index));
				}
			}
		}

		return found;
	}
}
