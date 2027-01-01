using Pyxie.Runtime.Processes;
using Pyxie.Runtime.Workspaces;

using Xunit;

namespace Pyxie.Tests.Support;

/// <summary>Asks git which files of a repository steer a harness, with the pathspecs the review sandbox takes them from the target branch by.</summary>
public static class SteeringPathFinder
{
	/// <summary>Commits files with the given paths to a repository of their own and finds those that <see cref="SteeringFiles.Pathspecs"/> match. Nothing is written to a working tree, so names that differ only in case stay apart on every machine.</summary>
	/// <param name="paths">The paths, from the repository root, with forward slashes.</param>
	/// <returns>The matching paths, in git's order.</returns>
	public static async Task<IReadOnlyList<string>> FindAsync(params string[] paths)
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		// On Windows git is set up to ignore case, and would read names that differ only in case as one file.
		await repository.RunGitAsync("config", "core.ignorecase", "false");
		await repository.RunGitAsync("read-tree", await repository.CommitPathsAsync("paths", paths, "content"));
		Assert.Equal(paths.Length + 1, Split(await ListAsync(repository)).Length);

		return Split(await ListAsync(repository, ["--", .. SteeringFiles.Pathspecs]));
	}

	private static async Task<string> ListAsync(TempGitRepository repository, params string[] arguments)
	{
		ProcessResult result = await repository.TryRunGitAsync(["ls-files", "-z", .. arguments]);
		Assert.True(result.Succeeded, result.Output);

		return result.StandardOutput;
	}

	private static string[] Split(string output)
	{
		return output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
	}
}
