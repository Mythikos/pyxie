using System.Globalization;

namespace Pyxie.Data.Services.Pipeline;

/// <summary>Shortens text that goes into rounds and briefings so it fits its limit, saying how much was cut.</summary>
public static class ReportText
{
	// Room for the "[truncated: N characters omitted]" marker, so a shortened value stays within its limit.
	private const int MarkerReserve = 64;

	/// <summary>Keeps the beginning and as much of the end as fits, where command output usually puts its summary, with a marker in the middle saying how much was cut.</summary>
	/// <param name="value">The text.</param>
	/// <param name="maxLength">The longest the result may be, marker included. Must be larger than <paramref name="headLength"/> plus 64.</param>
	/// <param name="headLength">How much of the beginning to keep.</param>
	/// <returns><paramref name="value"/> when it fits; otherwise its head, the marker, and its tail.</returns>
	public static string Excerpt(string value, int maxLength, int headLength)
	{
		if (value.Length <= maxLength)
		{
			return value;
		}

		int tailLength = Math.Max(0, maxLength - headLength - MarkerReserve);
		headLength = WholePrefix(value, headLength);
		if (tailLength > 0 && char.IsSurrogatePair(value, value.Length - tailLength - 1))
		{
			tailLength--;
		}

		string marker = string.Create(CultureInfo.InvariantCulture, $"\n[truncated: {value.Length - headLength - tailLength} characters omitted]\n");

		return string.Concat(value.AsSpan(0, headLength), marker, value.AsSpan(value.Length - tailLength));
	}

	/// <summary>Shortens a finding and its proof to share a length, each on its own so each keeps its beginning and end. The finding gets a third of the length and the proof the rest, and either may use what the other leaves.</summary>
	/// <param name="finding">What the challenger says is wrong.</param>
	/// <param name="proof">The proof of it.</param>
	/// <param name="maxLength">The longest the two may be together, markers included. Must be at least 300.</param>
	/// <returns>The two texts, each as it was when it fits.</returns>
	public static (string Finding, string Proof) ExcerptProven(string finding, string proof, int maxLength)
	{
		int findingLimit = Math.Max(maxLength / 3, maxLength - proof.Length);
		int proofLimit = maxLength - Math.Min(finding.Length, findingLimit);

		return (Excerpt(finding, findingLimit, findingLimit / 3), Excerpt(proof, proofLimit, proofLimit / 3));
	}

	/// <summary>Keeps the beginning, with a marker at the end saying how much was cut.</summary>
	/// <param name="value">The text.</param>
	/// <param name="maxLength">The longest the result may be, marker included. Must be larger than 64.</param>
	/// <returns><paramref name="value"/> when it fits; otherwise its head and the marker.</returns>
	public static string Truncate(string value, int maxLength)
	{
		if (value.Length <= maxLength)
		{
			return value;
		}

		int kept = WholePrefix(value, Math.Max(0, maxLength - MarkerReserve));
		string marker = string.Create(CultureInfo.InvariantCulture, $"\n[truncated: {value.Length - kept} characters omitted]");

		return string.Concat(value.AsSpan(0, kept), marker);
	}

	/// <summary>Shortens text to one line's worth, ending in an ellipsis when it was cut. Suited to notes, which have no room for a marker.</summary>
	/// <param name="value">The text.</param>
	/// <param name="maxLength">The longest the result may be, ellipsis included.</param>
	/// <returns><paramref name="value"/> when it fits; otherwise its first <paramref name="maxLength"/> - 1 characters and an ellipsis.</returns>
	public static string Clip(string value, int maxLength)
	{
		return value.Length <= maxLength ? value : string.Concat(value.AsSpan(0, WholePrefix(value, maxLength - 1)), "…");
	}

	private static int WholePrefix(string value, int length)
	{
		return length > 0 && char.IsSurrogatePair(value, length - 1) ? length - 1 : length;
	}
}
