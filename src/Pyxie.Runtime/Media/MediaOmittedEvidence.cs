namespace Pyxie.Runtime.Media;

/// <summary>How much evidence of earlier challenges a round was not given, because newer evidence had filled the limit.</summary>
/// <param name="FileCount">How many files were left out.</param>
/// <param name="TotalBytes">How many bytes they have together.</param>
public sealed record MediaOmittedEvidence(int FileCount, long TotalBytes)
{
	/// <summary>Gets why the files were left out.</summary>
	public string Reason { get; } = "over the limit";
}
