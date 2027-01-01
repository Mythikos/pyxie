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
}
