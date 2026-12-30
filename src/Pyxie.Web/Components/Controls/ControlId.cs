namespace Pyxie.Web.Components.Controls;

/// <summary>Makes the ids that tie elements together, such as a label and its field.</summary>
internal static class ControlId
{
	private static long s_last;

	/// <summary>Makes an id no other element has.</summary>
	/// <returns>The id.</returns>
	public static string Next()
	{
		return $"pyx-{Interlocked.Increment(ref s_last)}";
	}
}
