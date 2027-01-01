using Microsoft.EntityFrameworkCore;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Persistence;
using Pyxie.Data.Projects;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Data.Sqlite.Persistence;
using Pyxie.Tests.Runtime.Git;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Persistence;

/// <summary>A project whose challenges were recorded before proofs had a column of their own, when the report of a proven finding ended with its proof.</summary>
public sealed class ChallengedProjectUpgradeTests
{
	private const string ChallengeMigration = "20261231214950_AddChallenge";

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact]
	public async Task MigrateAsync_KeepsAProofThatEndsItsReport_AndTheProofCheckStillGetsIt()
	{
		await using ScratchFolder scratch = ScratchFolder.Create();
		await using (ProjectDbContext earlier = ProjectDatabaseFile.Open(scratch.Folder))
		{
			await earlier.Database.MigrateAsync(ChallengeMigration, Token);
			await earlier.Database.ExecuteSqlRawAsync("""
				INSERT INTO "Repositories" ("Source", "Path", "Origin", "TargetBranch", "ImportedUtc") VALUES (0, 'hub', 'source', 'main', '2026-12-31 00:00:00');
				INSERT INTO "Agents" ("Id", "Name", "Harness", "Authentication", "Command", "Arguments", "CanWork", "CanReview", "CanMerge", "CanChallenge") VALUES (1, 'Wanda', 0, 0, 'claude', '', 1, 1, 0, 0), (2, 'Chuck', 0, 0, 'claude', '', 0, 0, 0, 1);
				INSERT INTO "Cards" ("Id", "Name", "Description", "Lane", "SortOrder", "State", "AttemptLimit", "Attempt", "ResumeRound", "Version", "CategoryId", "WorkerAgentId", "ReviewerAgentId", "Challenge", "CreatedUtc", "UpdatedUtc") VALUES (1, 'Card', 'Text', 0, 0, 0, 5, 1, 6, 4, 1, 1, 1, 1, '2026-12-31 00:00:00', '2026-12-31 00:00:00');
				INSERT INTO "Rounds" ("CardId", "Sequence", "Kind", "Attempt", "StartedUtc", "EndedUtc", "Outcome", "Note", "Report") VALUES
					(1, 1, 0, 1, '2026-12-31 00:00:00', '2026-12-31 00:01:00', 0, NULL, 'Done'),
					(1, 2, 1, 1, '2026-12-31 00:01:00', '2026-12-31 00:01:00', 9, 'No gates are enabled.', NULL),
					(1, 3, 2, 1, '2026-12-31 00:01:00', '2026-12-31 00:02:00', 3, NULL, NULL),
					(1, 4, 5, 1, '2026-12-31 00:02:00', '2026-12-31 00:03:00', 16, 'It breaks', 'The finding' || char(10) || char(10) || '## Proof' || char(10) || char(10) || 'exit code 1'),
					(1, 5, 6, 1, '2026-12-31 00:03:00', '2026-12-31 00:04:00', 11, 'Needs a person', NULL);
				""", Token);
		}

		ResultAssert.Succeeded(await new SqliteProjectDatabase().MigrateAsync(scratch.Folder, Token));

		OpenProject open = new();
		open.Set(new Project { Id = 1, Name = "Upgraded", Folder = scratch.Folder });
		SqliteProjectDbContextFactory factory = new(open);
		await using (ProjectDbContext context = factory.CreateDbContext())
		{
			CardRound challenged = await context.Rounds.AsNoTracking().SingleAsync(round => round.Outcome == RoundOutcome.Challenged, Token);
			Assert.Equal(("The finding\n\n## Proof\n\nexit code 1", null, 0, 0L), (challenged.Report, challenged.Proof, challenged.OmittedEvidenceFiles, challenged.OmittedEvidenceBytes));
		}

		PipelineWork? check = await new CardPipelineService(factory, TimeProvider.System).ClaimNextAsync(Token);

		Assert.NotNull(check);
		Assert.Equal(RoundKind.ProofCheck, check.Kind);
		string finding = BriefingSections.GetUntil(check.Briefing ?? string.Empty, "The finding", "What to decide");
		Assert.Contains("It breaks", finding, StringComparison.Ordinal);
		Assert.Contains("The finding\n\n## Proof\n\nexit code 1", finding.ReplaceLineEndings("\n"), StringComparison.Ordinal);
	}
}
