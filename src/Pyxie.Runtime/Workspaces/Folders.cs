namespace Pyxie.Runtime.Workspaces;

/// <summary>File-system helpers for the folders Pyxie owns under the workspace root.</summary>
public static class Folders
{
	/// <summary>Deletes a folder and everything in it, if it exists. Only ever used on folders under the workspace root that git no longer tracks. An agent can have made what is in it, so a link is deleted and never followed.</summary>
	/// <param name="path">The folder.</param>
	public static void Delete(string path)
	{
		DirectoryInfo folder = new(path);
		if (!folder.Exists)
		{
			return;
		}

		if (IsLink(folder))
		{
			folder.Delete();

			return;
		}

		MakeDeletable(folder);
		folder.Delete(recursive: true);
	}

	// Windows refuses to delete a read-only file, which git's object files are; elsewhere it is the folder's own mode that decides.
	private static void MakeDeletable(DirectoryInfo folder)
	{
		const UnixFileMode Needed = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
		if (!OperatingSystem.IsWindows() && (folder.UnixFileMode & Needed) != Needed)
		{
			folder.UnixFileMode |= Needed;
		}

		foreach (FileSystemInfo entry in folder.EnumerateFileSystemInfos())
		{
			if (IsLink(entry))
			{
				continue;
			}

			if (entry is DirectoryInfo child)
			{
				MakeDeletable(child);
			}
			else if (OperatingSystem.IsWindows())
			{
				entry.Attributes = FileAttributes.Normal;
			}
		}
	}

	private static bool IsLink(FileSystemInfo entry)
	{
		return entry.LinkTarget is not null || entry.Attributes.HasFlag(FileAttributes.ReparsePoint);
	}
}
