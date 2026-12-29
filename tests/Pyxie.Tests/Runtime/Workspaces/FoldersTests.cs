using System.Runtime.Versioning;

using Pyxie.Runtime.Workspaces;
using Pyxie.Tests.Runtime.Git;

using Xunit;

namespace Pyxie.Tests.Runtime.Workspaces;

public sealed class FoldersTests
{
	public static bool HasUnixModes => !OperatingSystem.IsWindows();

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact]
	public async Task Delete_RemovesAFolderWithNestedAndReadOnlyFiles()
	{
		await using ScratchFolder scratch = ScratchFolder.Create("pyxie-folders");
		string folder = scratch.Combine("target");
		string nested = Path.Combine(folder, "objects", "ab");
		Directory.CreateDirectory(nested);
		string readOnly = Path.Combine(nested, "object");
		await File.WriteAllTextAsync(readOnly, "git marks its object files read-only", Token);
		File.SetAttributes(readOnly, FileAttributes.ReadOnly);
		await File.WriteAllTextAsync(Path.Combine(folder, "plain.txt"), "plain", Token);

		Folders.Delete(folder);

		Assert.False(Directory.Exists(folder), "The folder and everything in it must be gone.");
		Assert.True(Directory.Exists(scratch.Folder), "Only the folder is removed, not its parent.");
	}

	[Fact]
	public async Task Delete_ForAFolderThatDoesNotExist_DoesNothing()
	{
		await using ScratchFolder scratch = ScratchFolder.Create("pyxie-folders");

		Folders.Delete(scratch.Combine("missing"));

		Assert.True(Directory.Exists(scratch.Folder), "Deleting a missing folder must not touch anything else.");
	}

	[Fact(Skip = "Windows needs a privilege to make links and has no folder modes.", SkipUnless = nameof(HasUnixModes))]
	[UnsupportedOSPlatform("windows")]
	public async Task Delete_OfWhatAnAgentMade_RemovesLinksWithoutFollowingThemAndFoldersItMadeUnwritable()
	{
		await using ScratchFolder scratch = ScratchFolder.Create("pyxie-folders");
		string outside = scratch.Combine("outside");
		Directory.CreateDirectory(outside);
		string kept = Path.Combine(outside, "kept.txt");
		await File.WriteAllTextAsync(kept, "kept", Token);
		File.SetUnixFileMode(kept, UnixFileMode.UserRead);
		string folder = scratch.Combine("target");
		string closed = Path.Combine(folder, "closed");
		Directory.CreateDirectory(closed);
		await File.WriteAllTextAsync(Path.Combine(closed, "file"), "private", Token);
		File.SetUnixFileMode(closed, UnixFileMode.None);
		Directory.CreateSymbolicLink(Path.Combine(folder, "link"), outside);
		string topLink = scratch.Combine("top-link");
		Directory.CreateSymbolicLink(topLink, outside);

		Folders.Delete(folder);
		Folders.Delete(topLink);

		Assert.False(Directory.Exists(folder), "The folder must be gone, whatever modes were in it.");
		Assert.False(Path.Exists(topLink), "A link is deleted itself.");
		Assert.Equal("kept", await File.ReadAllTextAsync(kept, Token));
		Assert.Equal(UnixFileMode.UserRead, File.GetUnixFileMode(kept));
	}
}
