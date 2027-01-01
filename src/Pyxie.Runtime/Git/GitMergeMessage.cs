namespace Pyxie.Runtime.Git;

/// <summary>Something git said about a merge.</summary>
/// <param name="Type">git's stable name for the kind of message, such as <c>CONFLICT (contents)</c> or <c>Auto-merging</c>.</param>
/// <param name="Text">The message, for people, as one line (see <see cref="GitPath.ToString"/> for how a name with a line break is written).</param>
/// <param name="Paths">The paths the message is about.</param>
public sealed record GitMergeMessage(string Type, string Text, IReadOnlyList<GitPath> Paths)
{
	/// <summary>Gets a value indicating whether the message is about something git could not merge, and not about what it did.</summary>
	public bool IsConflict => Type.StartsWith("CONFLICT", StringComparison.Ordinal) || Type.StartsWith("ERROR", StringComparison.Ordinal);
}
