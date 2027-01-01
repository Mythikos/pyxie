using System.Globalization;

using Pyxie.Tests.Support;

namespace Pyxie.Tests.Runtime.Git;

/// <summary>A folder that one side of a merge splits in two while the other adds a file to it. git cannot tell which half the new file belongs in and reports a conflict, but no file conflicts: it leaves the new file where the other side added it.</summary>
public static class SplitFolder
{
	/// <summary>The folder that is split.</summary>
	public const string Folder = "shared";

	/// <summary>The file the other side adds to the folder.</summary>
	public const string AddedFile = Folder + "/added.txt";

	private const int FilesInEachHalf = 2;

	/// <summary>Gets the moves that split the folder, each as the arguments of a git command.</summary>
	public static IReadOnlyList<IReadOnlyList<string>> Moves { get; } = [.. Enumerable.Range(1, FilesInEachHalf * 2).Select(file => (IReadOnlyList<string>)["mv", Path(Folder, file), Path(file <= FilesInEachHalf ? "left" : "right", file)])];

	/// <summary>Commits the folder with its files, before the two sides part.</summary>
	/// <param name="repository">The repository.</param>
	/// <returns>A task that completes when the files are committed.</returns>
	public static async Task AddAsync(TempGitRepository repository)
	{
		for (int file = 1; file <= FilesInEachHalf * 2; file++)
		{
			await repository.WriteFileAsync(Path(Folder, file), string.Join('\n', Enumerable.Range(1, 9).Select(line => string.Create(CultureInfo.InvariantCulture, $"file {file} line {line}"))));
		}

		// git mv needs the folders it moves to.
		await repository.WriteFileAsync("left/kept.txt", "left");
		await repository.WriteFileAsync("right/kept.txt", "right");
		await repository.CommitAsync("Add the folder");
	}

	/// <summary>Splits the folder in a clone's checked-out branch, and commits it.</summary>
	/// <param name="clone">The clone.</param>
	/// <returns>A task that completes when the split is committed.</returns>
	public static async Task SplitAsync(ClonedRepository clone)
	{
		foreach (IReadOnlyList<string> move in Moves)
		{
			await clone.RunGitAsync([.. move]);
		}

		await clone.RunGitAsync("commit", "--quiet", "--message", "Split the folder");
	}

	private static string Path(string folder, int file)
	{
		return string.Create(CultureInfo.InvariantCulture, $"{folder}/file-{file}.txt");
	}
}
