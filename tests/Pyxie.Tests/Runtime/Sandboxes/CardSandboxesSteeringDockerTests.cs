using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Sandboxes;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Runtime.Git;
using Pyxie.Runtime.Processes;
using Pyxie.Runtime.Sandboxes;
using Pyxie.Runtime.Workspaces;
using Pyxie.Tests.Runtime.Orchestration;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Sandboxes;

/// <summary>What steers the harness of an agent that judges the work is the target branch's whatever links lead to it and whatever the card does to the files, the folders, and the links on the way. Each arrangement is opened in a real container, and every steering path is read through its file system and compared with a checkout of the target branch alone.</summary>
[Collection(DockerSandboxCollection.Name)]
public sealed class CardSandboxesSteeringDockerTests
{
	private const int CardId = 7;

	private readonly DockerImageFixture _image;

	public CardSandboxesSteeringDockerTests(DockerImageFixture image)
	{
		_image = image;
	}

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	private static string Branch => PipelineContract.BranchName(CardId);

	[Theory(Skip = DockerTestSwitch.NeedsDocker, SkipUnless = nameof(DockerTestSwitch.IsOn), SkipType = typeof(DockerTestSwitch), Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	[InlineData("a link to a file", "AGENTS.md -> docs/agent.md; docs/agent.md = target", "docs/agent.md = CARD")]
	[InlineData("a chain", "CLAUDE.md -> AGENTS.md; AGENTS.md -> docs/link; docs/link -> agent.md; docs/agent.md x= target", "docs/agent.md = CARD")]
	[InlineData("a chain the card redirects", "CLAUDE.md -> AGENTS.md; AGENTS.md -> docs/link; docs/link -> agent.md; docs/agent.md = target", "docs/link -> evil.md; docs/evil.md = CARD; AGENTS.md -> docs/evil.md")]
	[InlineData("a link to a folder", ".claude -> tools/claude; tools/claude/settings.json = target; tools/claude/hooks/run.sh x= target; tools/claude/style.md -> ../../docs/style.md; docs/style.md = target", "tools/claude/settings.json = CARD; tools/claude/commands/approve.md = CARD; tools/claude/hooks/run.sh = CARD; docs/style.md = CARD")]
	[InlineData("a folder with only steering files in it", ".claude -> cfg; cfg/AGENTS.md = target", "cfg/settings.json = CARD")]
	[InlineData("a link that dangles until the card gives it a destination", "GEMINI.md -> docs/later.md; .codex -> later", "docs/later.md = CARD; later/config.toml = CARD")]
	[InlineData("an absolute link back into the workspace", "AGENTS.md -> /work/repo/docs/agent.md; docs/agent.md = target; .claude -> /work/repo/cfg; cfg/settings.json = target", "docs/agent.md = CARD; cfg/settings.json = CARD")]
	[InlineData("a link out of the workspace and back", "AGENTS.md -> ../repo/docs/agent.md; docs/agent.md = target", "docs/agent.md = CARD")]
	[InlineData("a parent after a linked folder", "AGENTS.md -> shortcut/../agent.md; shortcut -> docs/deep; docs/deep/x = target; docs/agent.md = target's in docs; agent.md = target's at the root", "agent.md = CARD; docs/agent.md = CARD; shortcut -> evil/deep; evil/deep/x = CARD; evil/agent.md = CARD")]
	[InlineData("links between steering files", "AGENTS.md = target; CLAUDE.md -> AGENTS.md; GEMINI.md -> ./AGENTS.md; sub/CLAUDE.md -> ../AGENTS.md; .agents/skills/a/SKILL.md = target; .claude/skills -> ../.agents/skills; .codex -> .agents", "AGENTS.md = CARD; .agents/skills/a/SKILL.md = CARD; .agents/skills/b/SKILL.md = CARD; CLAUDE.md = CARD; - sub")]
	[InlineData("a linked folder below a steering folder", ".claude/skills/a -> ../../shared/a; shared/a/SKILL.md = target; .codex/skills -> ../.claude/skills", "shared/a/SKILL.md = CARD; shared/a/more.md = CARD; .claude/skills/b/SKILL.md = CARD")]
	[InlineData("a parent folder the card turns into a link", "docs/CLAUDE.md = target; docs/.claude/settings.json = target; docs/code.txt = target", "- docs; docs -> evil; evil/CLAUDE.md = CARD; evil/.claude/settings.json = CARD; evil/.claude/more.json = CARD")]
	[InlineData("a folder on a kept link's way that the card turns into a link", "CLAUDE.md -> docs/in/AGENTS.md; docs/in/AGENTS.md = target", "- docs/in; docs/in -> ../evil; evil/AGENTS.md = CARD")]
	[InlineData("a folder on a kept link's way that the card removes", "CLAUDE.md -> docs/in/AGENTS.md; docs/in/AGENTS.md = target", "- docs; docs = CARD")]
	[InlineData("a folder in the place of each", "AGENTS.md -> docs/agent.md; docs/agent.md = target; CLAUDE.md -> AGENTS.md; GEMINI.md = target; .claude -> cfg; cfg/a = target", "- AGENTS.md; AGENTS.md/AGENTS.md = CARD; - CLAUDE.md; CLAUDE.md/CLAUDE.md = CARD; - GEMINI.md; GEMINI.md/GEMINI.md = CARD; - .claude; .claude/b = CARD; docs/agent.md = CARD; cfg/a = CARD")]
	[InlineData("a file in the place of each", "AGENTS.md -> docs/agent.md; docs/agent.md = target; CLAUDE.md -> AGENTS.md; GEMINI.md = target; .claude -> cfg; cfg/a = target; .codex/a = target", "AGENTS.md = CARD; CLAUDE.md = CARD; GEMINI.md = CARD; .claude = CARD; - .codex; .codex = CARD; - docs; docs = CARD; - cfg; cfg = CARD")]
	[InlineData("a link in the place of each", "AGENTS.md -> docs/agent.md; docs/agent.md = target; CLAUDE.md -> AGENTS.md; GEMINI.md = target; .claude -> cfg; cfg/a = target; .codex/a = target", "evil/a = CARD; AGENTS.md -> evil/a; CLAUDE.md -> evil/a; GEMINI.md -> evil/a; .claude -> evil; - .codex; .codex -> evil; - docs; docs -> evil; - cfg; cfg -> evil")]
	[InlineData("attributes that change what is written", "AGENTS.md -> docs/agent.md; docs/agent.md = one $Id$\ntwo\n; CLAUDE.md = one $Id$\ntwo\n", ".gitattributes = * text eol=crlf ident working-tree-encoding=UTF-16\n; docs/agent.md = CARD")]
	[InlineData("a submodule in the place of a steering folder", ".claude @; pkg/.codex/sub @; AGENTS.md -> .claude; GEMINI.md -> .claude/evil.md", "- .claude; .claude/settings.json = CARD; .claude/evil.md = CARD; pkg/.codex/sub/config.toml = CARD")]
	[InlineData("names that are not plain text", "a\\rb/CLAUDE.md -> ../docs/p\nq; docs/p\\nq = target; not\\377utf8/.claude -> ../docs/é; docs/é/a\\tb = target; not\\377utf8/GEMINI.md -> .claude/a\tb", "docs/p\\rq = CARD; docs/p\\nq = CARD; a\\nb/CLAUDE.md = CARD; not\\376utf8/CLAUDE.md = CARD; docs/é/a\\tb = CARD")]
	[InlineData("links in a circle", "AGENTS.md -> CLAUDE.md; CLAUDE.md -> docs/back.md; docs/back.md -> ../AGENTS.md; .claude/all -> ../tools; tools/a = target; tools/back -> ../.claude; tools/self -> .; .codex/up -> ../..", "docs/back.md = CARD; tools/a = CARD; tools/b = CARD")]
	[InlineData("a folder at a steering file's name", "CLAUDE.md -> docs; docs/a = target; .codex -> conf/.env; conf/.env -> settings; conf/settings/config.toml = target", "- docs; docs = CARD; - conf/.env; conf/.env/config.toml = CARD; conf/settings/config.toml = CARD")]
	[InlineData("a file at a steering folder's name", ".claude -> docs/a; docs/a = target", "docs/a = CARD")]
	[InlineData("names in another case", "claude.md -> docs/agent.md; docs/agent.md = target; .Claude -> cfg; cfg/a = target; CLAUDE.md -> claude.md", "docs/agent.md = CARD; cfg/a = CARD; Claude.md = CARD; .CLAUDE/a = CARD")]
	[InlineData("no steering file", "docs/a = target", "AGENTS.md -> docs/a; docs/a = CARD; .claude -> docs; sub/CLAUDE.md = CARD")]
	[InlineData("a changed .gitmodules and a submodule among the card's", ".claude/a = target", ".gitattributes = * text\n; .gitmodules = [submodule \"x\"]\r\n\tpath = .claude/x\r\n\turl = /nowhere\r\n; .claude/x @; .claude/a = CARD")]
	public async Task ReviewRound_WithLinksAmongTheSteeringFiles_FindsWhatTheTargetBranchHasThere(string arrangement, string target, string card)
	{
		await using DockerSandboxRig rig = new(_image);
		await using CardSandbox opened = await OpenReviewAsync(rig, target, card);

		string found = await SteeringView.OfWorkspaceAsync(opened, Token);
		Assert.Equal(await SteeringView.OfTargetAsync(opened, Token), found);
		Assert.False(found.Contains("CARD", StringComparison.Ordinal), $"The card steers the reviewer with {arrangement}:\n{found}");
		Assert.Equal(string.Empty, await SteeringView.RunAsync(opened, "git", ["ls-files", "--others"], Token));
	}

	[Fact(Skip = DockerTestSwitch.NeedsDocker, SkipUnless = nameof(DockerTestSwitch.IsOn), SkipType = typeof(DockerTestSwitch), Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task ReviewRound_WithLinksAmongTheSteeringFiles_KeepsThoseThatLeadToOthersAndLeavesTheCardsFilesAlone()
	{
		await using DockerSandboxRig rig = new(_image);
		await using CardSandbox opened = await OpenReviewAsync(rig, "AGENTS.md -> docs/agent.md; docs/agent.md = target; CLAUDE.md -> AGENTS.md; .agents/skills/a/SKILL.md = target; .claude/skills -> ../.agents/skills; app.sh = target", "docs/agent.md = CARD; app.sh x= CARD; notes -> docs; .gitattributes = *.txt text\n");

		Assert.Equal("T  AGENTS.md", (await SteeringView.RunAsync(opened, "git", ["status", "--porcelain"], Token)).TrimEnd());
		Assert.Equal("AGENTS.md\n../.agents/skills\ndocs", (await SteeringView.RunAsync(opened, "readlink", ["CLAUDE.md", ".claude/skills", "notes"], Token)).TrimEnd());
		Assert.Equal("CARDCARD", await SteeringView.RunAsync(opened, "sh", ["-c", "test -x app.sh && cat app.sh docs/agent.md"], Token));
		Assert.Equal("exclude", (await SteeringView.RunAsync(opened, "ls", [".git/info"], Token)).TrimEnd());
	}

	private static PipelineWork Review => new(CardId, "Add the feature", RoundId: 2, Sequence: 2, RoundKind.Review, Attempt: 1, new AgentSnapshot("Shell", HarnessKind.Other, "sh", "-c true", AgentAuthentication.None), "Review.");

	// Opens a review of a card that starts from the target branch's files and changes them.
	private static async Task<CardSandbox> OpenReviewAsync(DockerSandboxRig rig, string target, string card)
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using TempGitRepository hub = await CreateHubAsync(source, rig);
		await hub.CommitChangesAsync(TempGitRepository.MainBranch, target);
		await hub.CommitChangesAsync(Branch, card);
		using ProcessRunner runner = new(TimeProvider.System);
		using RepositoryLock repositoryLock = new();
		using SandboxImageBuilds imageBuilds = new(rig.Sandboxes, TimeProvider.System);
		CardSandboxes cards = new(rig.Sandboxes, imageBuilds, new StandInSignIns(), new GitClient(runner), repositoryLock);

		return await cards.OpenAsync(Context(rig, hub), Review, Token);
	}

	private static async Task<TempGitRepository> CreateHubAsync(TempGitRepository source, DockerSandboxRig rig)
	{
		string hubPath = WorkspaceLayout.HubPath(rig.Folder);
		await source.RunGitAsync("clone", "--quiet", "--bare", "--", source.Folder, hubPath);

		return await TempGitRepository.AttachAsync(hubPath);
	}

	private static CardRoundContext Context(DockerSandboxRig rig, TempGitRepository hub)
	{
		Repository repository = new() { Path = hub.Folder, Origin = hub.Folder, TargetBranch = TempGitRepository.MainBranch };

		return new CardRoundContext(rig.Folder, SandboxNames.ProjectKey(rig.Folder), repository, SandboxDefaults.Dockerfile);
	}
}
