namespace Pyxie.Runtime.Workspaces;

/// <summary>The files in a repository that steer an agent harness: its settings, its instructions, and the tools it may use. A worker can change them on its card, so an agent that judges the work gets the target branch's versions in its workspace, and a worker cannot steer how its work is judged. The card's changes to them are still reviewed as code.</summary>
public static class SteeringFiles
{
	private static readonly string[] s_folders = [".claude", ".codex", ".dsh", ".agents", ".gemini"];

	private static readonly string[] s_files = ["CLAUDE.md", "CLAUDE.local.md", "AGENTS.md", "AGENTS.override.md", ".mcp.json", "AGENTS.local.md", "GEMINI.md", ".env"];

	/// <summary>Gets git pathspecs that match every steering file anywhere in a repository, whatever the case of its name: the files by name, and the folders with all they hold. A folder is also matched by its own name, because a card can commit a link there. A folder that only has the name of a steering file, such as a Python environment called <c>.env</c>, is not matched.</summary>
	public static IReadOnlyList<string> Pathspecs { get; } =
	[
		.. s_files.Select(name => $":(icase,glob)**/{name}"),
		.. s_folders.SelectMany(name => new[] { $":(icase,glob)**/{name}", $":(icase,glob)**/{name}/**" }),
	];
}
