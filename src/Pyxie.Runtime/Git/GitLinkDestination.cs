namespace Pyxie.Runtime.Git;

/// <summary>What a link leads to in a commit: a file, or a folder.</summary>
/// <param name="File">The file, or <see langword="null"/> when it is a folder.</param>
/// <param name="Folder">The folder, or <see langword="null"/> when it is a file.</param>
/// <param name="LinksFollowed">How many links were followed on the way, the first one included.</param>
public sealed record GitLinkDestination(GitObject? File, GitFolder? Folder, int LinksFollowed);
