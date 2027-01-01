namespace Pyxie.Runtime.Git;

/// <summary>A path git could not merge.</summary>
/// <param name="Path">The path. One side, or both, may have the file under another name: git follows files that moved, and makes up a name (<c>name~side</c>) when a folder is in the way.</param>
/// <param name="Ours">What the merge had for our side, or <see langword="null"/> when our side has nothing here. When both sides moved the file differently, this is already git's own merge of the file, with its conflict markers.</param>
/// <param name="Theirs">The same for their side.</param>
public sealed record GitConflict(GitPath Path, GitObject? Ours, GitObject? Theirs);
