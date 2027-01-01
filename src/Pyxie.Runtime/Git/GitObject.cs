namespace Pyxie.Runtime.Git;

/// <summary>What a tree holds at a path: the object, and the mode that says what it is there.</summary>
/// <param name="Mode">The mode as git writes it, in octal: <c>100644</c> and <c>100755</c> for a file.</param>
/// <param name="Id">The object's full hash, which names its content and nothing else.</param>
public sealed record GitObject(string Mode, string Id)
{
	private const string FolderMode = "040000";
	private const string LinkMode = "120000";
	private const string RegularFilePrefix = "100";

	/// <summary>Gets a value indicating whether it is a regular file, executable or not, so the object is the file's content. A link's object is the path it leads to, and a submodule's is a commit of another repository.</summary>
	public bool IsFile => Mode.StartsWith(RegularFilePrefix, StringComparison.Ordinal);

	/// <summary>Gets a value indicating whether it is a folder, so the object is a tree.</summary>
	public bool IsFolder => Mode == FolderMode;

	/// <summary>Gets a value indicating whether it is a symbolic link, so the object is the path it leads to.</summary>
	public bool IsLink => Mode == LinkMode;
}
