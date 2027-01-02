namespace Pyxie.Runtime.Workspaces;

/// <summary>Where git separated the sides of a merge's conflicts: the text before and after each separator, with either side there or gone. In a file that did not conflict, a line of <c>=</c> is a heading's underline unless it stands in such a place, where it came with text that was moved out of a conflict.</summary>
internal sealed class SeparatorPlaces
{
	private readonly HashSet<(string? Before, string? After)> _places = [];

	/// <summary>Gets whether git wrote longer markers somewhere, which it does where a file goes by more than one name.</summary>
	public bool HasLongerMarkers { get; private set; }

	/// <summary>Adds the places in a file that conflicted.</summary>
	/// <param name="lines">The file's lines as git's own merge left them, with its markers.</param>
	/// <param name="ours">What that merge calls the first side.</param>
	/// <param name="theirs">What it calls the second side.</param>
	public void Add(IReadOnlyList<string> lines, string ours, string theirs)
	{
		(int[] before, int[] after) = FindText(lines);

		// git merges files that came to one name each by itself first, so conflicts can stand in the sides of another.
		Stack<(int Open, List<int> Separators)> conflicts = [];
		for (int index = 0; index < lines.Count; index++)
		{
			if (Names(lines[index], '<', ours))
			{
				conflicts.Push((index, []));
			}
			else if (conflicts.Count > 0 && ConflictMarkers.IsSeparator(lines[index]))
			{
				conflicts.Peek().Separators.Add(index);
			}
			else if (conflicts.Count > 0 && Names(lines[index], '>', theirs))
			{
				(int open, List<int> separators) = conflicts.Pop();
				foreach (int separator in separators)
				{
					foreach (int from in new[] { before[separator], before[open] })
					{
						_places.Add((At(lines, from), At(lines, after[separator])));
						_places.Add((At(lines, from), At(lines, after[index])));
					}
				}
			}
		}

		bool Names(string line, char sign, string side)
		{
			int length = ConflictMarkers.LengthOf(line);
			if (length == 0 || line[0] != sign || string.CompareOrdinal(line, length + 1, side, 0, side.Length) != 0)
			{
				return false;
			}

			// Where a file has more than one name, git puts the name after the side.
			HasLongerMarkers |= line.Length > length + 1 + side.Length;

			return true;
		}
	}

	/// <summary>Finds the separators of a file that stand in one of the places.</summary>
	/// <param name="lines">The file's lines.</param>
	/// <param name="separators">The lines that could be one, by their index from 0.</param>
	/// <returns>Those that do.</returns>
	public IEnumerable<int> Find(IReadOnlyList<string> lines, IReadOnlyCollection<int> separators)
	{
		if (separators.Count == 0 || _places.Count == 0)
		{
			return [];
		}

		(int[] before, int[] after) = FindText(lines);

		return separators.Where(line => _places.Contains((At(lines, before[line]), At(lines, after[line]))));
	}

	private static string? At(IReadOnlyList<string> lines, int index)
	{
		return index >= 0 && index < lines.Count ? lines[index] : null;
	}

	// For each line, the nearest one before and after it that is neither blank nor like a marker.
	private static (int[] Before, int[] After) FindText(IReadOnlyList<string> lines)
	{
		int[] before = new int[lines.Count];
		int[] after = new int[lines.Count];
		for ((int index, int text) = (0, -1); index < lines.Count; index++)
		{
			before[index] = text;
			text = IsText(lines[index]) ? index : text;
		}

		for ((int index, int text) = (lines.Count - 1, lines.Count); index >= 0; index--)
		{
			after[index] = text;
			text = IsText(lines[index]) ? index : text;
		}

		return (before, after);

		static bool IsText(string line)
		{
			return !string.IsNullOrWhiteSpace(line) && ConflictMarkers.LengthOf(line) < ConflictMarkers.Length;
		}
	}
}
