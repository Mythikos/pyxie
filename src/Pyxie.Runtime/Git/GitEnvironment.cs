using System.Collections.Frozen;

namespace Pyxie.Runtime.Git;

/// <summary>The environment every git command of Pyxie's gets, on the machine and in a sandbox alike. git takes settings from variables that may be set where it runs, by the machine or by a project's image, and says nothing when one of them changes what a command does.</summary>
public static class GitEnvironment
{
	/// <summary>Gets the variables that make a pathspec mean what it says. With any of them on, git reads every pathspec another way, matches other files or none, and reports success.</summary>
	public static IReadOnlyDictionary<string, string> Pathspecs { get; } = new Dictionary<string, string>
	{
		["GIT_LITERAL_PATHSPECS"] = "0",
		["GIT_GLOB_PATHSPECS"] = "0",
		["GIT_NOGLOB_PATHSPECS"] = "0",
		["GIT_ICASE_PATHSPECS"] = "0",
	}.ToFrozenDictionary();
}
