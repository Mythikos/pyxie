namespace Pyxie.Runtime.Media;

/// <summary>The lines a round's report gets about its media. The receipt keeps them too, and only some of them say what became of an entry the round published (see <see cref="AnswersForEntry"/>).</summary>
internal static class MediaProblems
{
	/// <summary>The line for a collection that did not get to everything.</summary>
	public const string Uncollected = "This round's files could not all be collected. Any it published that are not attached to it are lost.";

	/// <summary>The line for a receipt that was damaged.</summary>
	public const string Damaged = "Pyxie's record of this round's files was damaged, so some of them may be missing.";

	private const string NotSuppliedPrefix = "Not supplied to this round, because the stored file is missing or changed: ";
	private const string NoManifestPrefix = "Media could not be collected: ";

	/// <summary>Makes the line for files the round was not given.</summary>
	/// <param name="files">The files.</param>
	/// <returns>The line.</returns>
	public static string NotSupplied(string files)
	{
		return $"{NotSuppliedPrefix}{files}.";
	}

	/// <summary>Makes the line for a manifest that could not be read, so none of its entries were.</summary>
	/// <param name="reason">Why.</param>
	/// <returns>The line.</returns>
	public static string NoManifest(string reason)
	{
		return $"{NoManifestPrefix}{reason}";
	}

	/// <summary>Determines whether a line says what became of one entry of the round's manifest. 1.0.0 wrote other words for an entry that failed, so a line is taken for one unless it is known to be something else.</summary>
	/// <param name="problem">The line.</param>
	/// <returns><see langword="true"/> for an entry that could not be attached; <see langword="false"/> for a line about the round or the collection as a whole.</returns>
	public static bool AnswersForEntry(string problem)
	{
		return problem is not (Uncollected or Damaged) && !problem.StartsWith(NotSuppliedPrefix, StringComparison.Ordinal) && !problem.StartsWith(NoManifestPrefix, StringComparison.Ordinal);
	}
}
