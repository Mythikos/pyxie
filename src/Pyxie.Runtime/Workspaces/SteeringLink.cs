using Pyxie.Runtime.Git;

namespace Pyxie.Runtime.Workspaces;

/// <summary>A symbolic link among the files that steer a harness, which leads to something in its commit.</summary>
/// <param name="Path">Where the link is.</param>
/// <param name="Folder">The folder it is in.</param>
/// <param name="Link">The link.</param>
/// <param name="Destination">What it leads to in the commit, followed to the end.</param>
/// <param name="Neighbor">The path the link names, when it is written so plainly that the names alone say where it leads: up, and then down through folders; otherwise <see langword="null"/>.</param>
internal sealed record SteeringLink(GitPath Path, GitFolder Folder, GitObject Link, GitLinkDestination Destination, GitPath? Neighbor);
