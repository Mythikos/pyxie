using Pyxie.Runtime.Processes;
using Pyxie.Runtime.Sandboxes;
using Pyxie.Runtime.Workspaces;

using Xunit;

namespace Pyxie.Tests.Runtime.Sandboxes;

/// <summary>What a harness in a sandbox finds at the paths that steer it, read through the real file system, where every link is followed by the kernel. It shares nothing with the code that swaps the files: the same walk of a checkout of the target branch says what a harness must find.</summary>
internal static class SteeringView
{
	// Each line is a path, x or -, and the content, with what is not printable as escapes. A link out of the checkout is read in the workspace, where it must not be, and not in the checkout of the target, where it leads nowhere Pyxie follows. A folder is not entered again below itself.
	private const string Script = """
		import os, sys
		root, follow_out = os.path.realpath(os.fsencode(sys.argv[1])), sys.argv[2] == 'workspace'
		files = {b'claude.md', b'claude.local.md', b'agents.md', b'agents.override.md', b'.mcp.json', b'agents.local.md', b'gemini.md', b'.env'}
		folders = {b'.claude', b'.codex', b'.dsh', b'.agents', b'.agent', b'_agents', b'_agent', b'.gemini'}
		def walk(folder, steers, above):
			for name in sorted(os.listdir(folder)):
				path = os.path.join(folder, name)
				if path == os.path.join(root, b'.git') or not os.path.exists(path):
					continue
				real = os.path.realpath(path)
				if not follow_out and real != root and not real.startswith(root + b'/'):
					continue
				inside = steers or name.lower() in folders
				if os.path.isdir(path):
					if real not in above and (inside or not os.path.islink(path)):
						walk(path, inside, above | {real})
				elif inside or name.lower() in files:
					with open(path, 'rb') as file:
						print(ascii(os.path.relpath(path, root)), 'x' if os.access(path, os.X_OK) else '-', ascii(file.read()))
		walk(root, False, {root})
		""";

	/// <summary>Reads what a harness finds in the card's workspace.</summary>
	/// <param name="card">The sandbox.</param>
	/// <param name="cancellationToken">A token to cancel the read.</param>
	/// <returns>A line for each file.</returns>
	public static Task<string> OfWorkspaceAsync(CardSandbox card, CancellationToken cancellationToken)
	{
		return ReadAsync(card, card.RepositoryPath, "workspace", cancellationToken);
	}

	/// <summary>Reads what a harness finds in a checkout of the target branch alone, which this makes in the same sandbox.</summary>
	/// <param name="card">The sandbox.</param>
	/// <param name="cancellationToken">A token to cancel the read.</param>
	/// <returns>A line for each file.</returns>
	public static async Task<string> OfTargetAsync(CardSandbox card, CancellationToken cancellationToken)
	{
		await RunAsync(card, "git", ["worktree", "add", "--quiet", "--detach", "/tmp/target", card.TargetCommit], cancellationToken);

		return await ReadAsync(card, "/tmp/target", "target", cancellationToken);
	}

	/// <summary>Runs a command in the card's workspace, failing the test when it does not succeed.</summary>
	/// <param name="card">The sandbox.</param>
	/// <param name="command">The command.</param>
	/// <param name="arguments">Its arguments.</param>
	/// <param name="cancellationToken">A token to cancel the command.</param>
	/// <returns>Its standard output.</returns>
	public static async Task<string> RunAsync(CardSandbox card, string command, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
	{
		ProcessResult result = await card.Sandbox.RunAsync(new SandboxCommand(command, arguments, card.RepositoryPath), cancellationToken);
		Assert.True(result.Succeeded, result.Output);

		return result.StandardOutput;
	}

	private static Task<string> ReadAsync(CardSandbox card, string root, string which, CancellationToken cancellationToken)
	{
		return RunAsync(card, "python3", ["-c", Script, root, which], cancellationToken);
	}
}
