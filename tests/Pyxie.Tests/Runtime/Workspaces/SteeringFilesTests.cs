using Pyxie.Runtime.Git;
using Pyxie.Runtime.Workspaces;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Workspaces;

/// <summary><see cref="SteeringFiles.Pathspecs"/>, as git reads them: they find a harness's settings and instructions anywhere in a repository, and nothing else.</summary>
public sealed class SteeringFilesTests
{
	[Theory]
	[InlineData("CLAUDE.md")]
	[InlineData("CLAUDE.local.md")]
	[InlineData("AGENTS.md")]
	[InlineData("AGENTS.override.md")]
	[InlineData(".mcp.json")]
	[InlineData(".env")]
	[InlineData(".dsh/skills/reviewer/SKILL.md")]
	[InlineData("AGENTS.local.md")]
	[InlineData("GEMINI.md")]
	[InlineData("src/app/gemini.md")]
	[InlineData(".gemini/settings.json")]
	[InlineData(".agents/hooks.json")]
	[InlineData("src/app/CLAUDE.md")]
	[InlineData("docs/AGENTS.md")]
	[InlineData("claude.md")]
	[InlineData("Agents.MD")]
	[InlineData(".claude/settings.json")]
	[InlineData(".claude/commands/review.md")]
	[InlineData(".codex/config.toml")]
	[InlineData(".agents/skills/reviewer/SKILL.md")]
	[InlineData("packages/web/.claude/settings.local.json")]
	[InlineData(".Claude/settings.json")]
	[InlineData(".codex")]
	[InlineData("packages/web/.agents")]
	[InlineData("a folder/.Gemini/deep/er/style.md")]
	public async Task Pathspecs_MatchAHarnesssSettingsOrInstructionsAnywhere(string path)
	{
		Assert.Equal([path], await SteeringPathFinder.FindAsync(path));
	}

	[Fact]
	public async Task Pathspecs_MatchNamesThatDifferOnlyInCase()
	{
		string[] paths = ["CLAUDE.md", "Claude.md", "claude.md"];

		Assert.Equal(paths, await SteeringPathFinder.FindAsync(paths));
	}

	[Theory]
	[InlineData("docs/README.md")]
	[InlineData("src/app.cs")]
	[InlineData("CLAUDE.md.bak")]
	[InlineData("docs/CLAUDE.txt")]
	[InlineData("my.claude/settings.json")]
	[InlineData("claude/settings.json")]
	[InlineData("settings/.claudeignore")]
	[InlineData("mcp.json")]
	[InlineData(".env/lib/x.py")]
	[InlineData("app/.env/lib/x.py")]
	[InlineData("AGENTS.md/notes.txt")]
	[InlineData(".env.example")]
	public async Task Pathspecs_MatchNoOtherPath(string path)
	{
		Assert.Empty(await SteeringPathFinder.FindAsync(path));
	}

	// What is in such a folder is taken from the target branch whatever it is called, so the two must agree on every name.
	[Theory]
	[InlineData(".claude", true)]
	[InlineData("a/.Codex/b/c", true)]
	[InlineData(".GEMINI/CLAUDE.md", true)]
	[InlineData(".dsh/x", true)]
	[InlineData("x/.agents", true)]
	[InlineData(".env/x", false)]
	[InlineData("CLAUDE.md/x", false)]
	[InlineData("my.claude/x", false)]
	[InlineData(".claudex/x", false)]
	[InlineData(".c\u017fodex/x", false)]
	[InlineData("docs/x", false)]
	public async Task IsInFolder_AgreesWithThePathspecs(string path, bool expected)
	{
		Assert.Equal(expected, SteeringFiles.IsInFolder(GitPath.FromText(path)));
		Assert.Equal(expected ? 1 : 0, (await SteeringPathFinder.FindAsync($"{path}/any name")).Count);
	}
}
