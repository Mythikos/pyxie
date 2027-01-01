using System.Globalization;

using Pyxie.Runtime.Git;
using Pyxie.Runtime.Sandboxes;
using Pyxie.Runtime.Workspaces;
using Pyxie.Tests.Runtime.Git;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Workspaces;

/// <summary>What belongs at each steering path according to a commit of the target branch. A link stays only when it leads to another file on the list; any other is replaced by what it leads to in the commit, or left out. Commits and results are written the way <see cref="TempGitRepository.CommitChangesAsync"/> takes them.</summary>
public sealed class TargetSteeringFilesTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Theory]
	[InlineData("no steering files", "docs/a = a; link -> docs/a", "")]
	[InlineData("no links", "AGENTS.md = a; sub/CLAUDE.md x= b; .claude/x/y = c; docs/a = d", ".claude/x/y = c; AGENTS.md = a; sub/CLAUDE.md x= b")]
	[InlineData("a link to an ordinary file", "AGENTS.md -> docs/a; docs/a x= a", "AGENTS.md x= a")]
	[InlineData("links to a file that is listed", "AGENTS.md = a; CLAUDE.md -> AGENTS.md; GEMINI.md -> ./AGENTS.md; x/y/CLAUDE.md -> ../../AGENTS.md; .claude/a.md -> ../AGENTS.md", ".claude/a.md -> ../AGENTS.md; AGENTS.md = a; CLAUDE.md -> AGENTS.md; GEMINI.md -> ./AGENTS.md; x/y/CLAUDE.md -> ../../AGENTS.md")]
	[InlineData("a link to a link that is replaced", "CLAUDE.md -> AGENTS.md; AGENTS.md -> docs/a; docs/a = a", "AGENTS.md = a; CLAUDE.md -> AGENTS.md")]
	[InlineData("a link that is not written plainly", "AGENTS.md = a; docs/b = b; CLAUDE.md -> docs/../AGENTS.md; GEMINI.md -> .//AGENTS.md; sub/CLAUDE.md -> .././AGENTS.md", "AGENTS.md = a; CLAUDE.md = a; GEMINI.md = a; sub/CLAUDE.md -> .././AGENTS.md")]
	[InlineData("a link through a linked folder", "CLAUDE.md -> docs/AGENTS.md; docs -> real; real/AGENTS.md = a", "CLAUDE.md = a; real/AGENTS.md = a")]
	[InlineData("a link to an ordinary folder", ".claude -> cfg; cfg/a = a; cfg/b/c x= c; cfg/up -> ../docs/d; docs/d = d; cfg/gone -> gone; cfg/module @", ".claude/a = a; .claude/b/c x= c; .claude/up = d")]
	[InlineData("a link to an ordinary folder that holds only steering files", ".claude -> cfg; cfg/AGENTS.md = a", ".claude/AGENTS.md = a; cfg/AGENTS.md = a")]
	[InlineData("links to folders that are listed", ".agents/skills/a = a; .claude/skills -> ../.agents/skills; .codex -> .agents; .gemini -> .codex", ".agents/skills/a = a; .claude/skills -> ../.agents/skills; .codex -> .agents; .gemini -> .codex")]
	[InlineData("links to folders that are replaced", ".agents -> cfg; cfg/skills/a = a; .claude/skills -> ../.agents/skills; .codex -> .agents", ".agents/skills/a = a; .claude/skills/a = a; .codex -> .agents")]
	[InlineData("a link to a folder in which nothing is listed", ".agents/x -> gone; .claude -> .agents", "")]
	[InlineData("links that lead nowhere", "AGENTS.md -> gone; CLAUDE.md -> /docs/a; GEMINI.md -> ../repo/docs/a; .mcp.json -> docs/a/; .env -> docs/module; .claude -> .codex; .codex -> .claude; docs/a = a; docs/module @", "")]
	[InlineData("a submodule", ".claude @; .codex/x @; AGENTS.md -> .claude; GEMINI.md -> .claude/a", ".claude @; .codex/x @")]
	[InlineData("a folder at a steering file's name", ".env -> python; python/a = a; .codex -> sub/.env; sub/.env -> ../python", ".codex/a = a")]
	[InlineData("a folder at a steering file's name in a steering folder", ".claude/.env -> ../python; python/a = a", ".claude/.env/a = a")]
	[InlineData("a folder inside itself", ".claude/a = a; .claude/tools -> ../tools; tools/b = b; tools/back -> ../.claude; tools/self -> .; .claude/root -> ../; .claude/here -> ../.claude", ".claude/a = a; .claude/here -> ../.claude; .claude/tools/b = b")]
	[InlineData("a link to the copy of a folder it is in", ".codex/b.md -> ../cfg; cfg/CLAUDE.md = a; cfg/tools/.claude -> ../../.codex/b.md", ".codex/b.md/CLAUDE.md = a; cfg/CLAUDE.md = a; cfg/tools/.claude -> ../../.codex/b.md")]
	[InlineData("names that differ only in their bytes", "sub/CLAUDE.md -> ../p\rq; p\\rq = r; p\\nq = n; not\\377utf8/AGENTS.md = a", "not\\377utf8/AGENTS.md = a; sub/CLAUDE.md = r")]
	public async Task ListAsync_ListsWhatTheTargetBranchHasAtEachSteeringPath(string arrangement, string target, string expected)
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();

		IReadOnlyDictionary<GitPath, GitObject> files = await ListAsync(repository, await repository.CommitChangesAsync("target", target));

		Assert.True(expected == await DescribeAsync(repository, files), $"With {arrangement}:\n{await DescribeAsync(repository, files)}");
	}

	[Fact]
	public async Task ListAsync_WhenLinksStandForTooManyFiles_NamesTheLink()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		IEnumerable<string> doubling = Enumerable.Range(0, 20).SelectMany(number => new[] { $"f{number}/a -> ../f{number + 1}", $"f{number}/b -> ../f{number + 1}" });
		string commit = await repository.CommitChangesAsync("target", string.Join("; ", doubling.Append("f20/file = text").Append(".claude -> f0")));

		SandboxException exception = await Assert.ThrowsAsync<SandboxException>(() => ListAsync(repository, commit));

		Assert.Contains("link .claude leads to more than 100000 files", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ListAsync_InARepositoryWithLongerHashes_ListsTheSame()
	{
		await using ScratchFolder scratch = ScratchFolder.Create();
		await using TempGitRepository outer = await TempGitRepository.CreateAsync();
		await outer.RunGitAsync("init", "--quiet", "--object-format=sha256", "-b", TempGitRepository.MainBranch, scratch.Folder);
		await using TempGitRepository repository = await TempGitRepository.AttachAsync(scratch.Folder);
		await repository.CommitFileAsync(TempGitRepository.InitialFile, TempGitRepository.InitialContent);

		IReadOnlyDictionary<GitPath, GitObject> files = await ListAsync(repository, await repository.CommitChangesAsync("target", "AGENTS.md -> docs/a; docs/a = a; CLAUDE.md -> AGENTS.md"));

		Assert.Equal("AGENTS.md = a; CLAUDE.md -> AGENTS.md", await DescribeAsync(repository, files));
	}

	private static Task<IReadOnlyDictionary<GitPath, GitObject>> ListAsync(TempGitRepository repository, string commit)
	{
		return TargetSteeringFiles.ListAsync(repository.Git, repository.Folder, commit, Token);
	}

	private static async Task<string> DescribeAsync(TempGitRepository repository, IReadOnlyDictionary<GitPath, GitObject> files)
	{
		List<string> lines = [];
		foreach ((GitPath path, GitObject file) in files)
		{
			string name = path.ToString().Trim('"');
			lines.Add(file.Mode switch
			{
				"160000" => $"{name} @",
				TempGitRepository.LinkMode => $"{name} -> {await ReadAsync(file)}",
				TempGitRepository.ExecutableMode => $"{name} x= {await ReadAsync(file)}",
				TempGitRepository.FileMode => $"{name} = {await ReadAsync(file)}",
				_ => string.Create(CultureInfo.InvariantCulture, $"{name} has mode {file.Mode}"),
			});
		}

		return string.Join("; ", lines);

		Task<string> ReadAsync(GitObject file)
		{
			return repository.RunGitAsync("cat-file", "blob", file.Id);
		}
	}
}
