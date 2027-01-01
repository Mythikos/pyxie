using System.Globalization;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Instructions;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services;
using Pyxie.Data.Services.ReadModels;
using Pyxie.Data.Sqlite.Persistence;
using Pyxie.Runtime.Projects;
using Pyxie.Tests.Runtime.Git;
using Pyxie.Tests.Runtime.Orchestration;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Persistence;

/// <summary>A project made by a published release opens in this build with everything in it, and what it was before is kept beside it. <c>Fixtures/project-v1.0.0.db</c> is the database of a project the published v1.0.0 Linux build made and ran: one card merged after gates, a review, and a target branch that moved, one merged and closed, one stopped in Error after its last attempt, and one waiting. It is never regenerated.</summary>
public sealed class ReleasedProjectUpgradeTests
{
	private const string ReleasedMigration = "20261119015722_InitialCreate";
	private const string InstructionsMigration = "20261229155603_AddProjectInstructions";
	private const string RegeneratedMigration = "20261121085826_InitialCreate";

	private static readonly string s_fixture = Path.Combine(AppContext.BaseDirectory, "Persistence", "Fixtures", "project-v1.0.0.db");

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact]
	public async Task OpeningAVersion1Project_KeepsItsCardsHistoryAndSettings()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new();
		await harness.ConnectRepositoryAsync(source);
		Project project = harness.OpenProject.Current ?? throw new InvalidOperationException("The import opened no project.");
		await using AsyncServiceScope scope = harness.CreateScope();
		ProjectSessions sessions = scope.ServiceProvider.GetRequiredService<ProjectSessions>();
		ResultAssert.Succeeded(await sessions.CloseAsync(project.Id, Token));
		File.Copy(s_fixture, DatabaseFiles.PathIn(project.Folder), overwrite: true);

		ResultAssert.Succeeded(await sessions.OpenAsync(project.Id, Token));

		IReadOnlyList<BoardCard> board = await harness.GetBoardAsync();
		Assert.Equal([(1, "Add a greeting", CardLane.Complete, CardState.Ready), (3, "Fix the crash", CardLane.Queue, CardState.Error), (4, "Write the docs", CardLane.Queue, CardState.Ready)], board.OrderBy(card => card.Card.Id).Select(card => (card.Card.Id, card.Card.Name, card.Card.Lane, card.Card.State)));
		Assert.Equal("Write greeting.txt with a **hello**.", board.Single(card => card.Card.Id == 1).Card.Description);
		WorkCard closed = ResultAssert.Succeeded(await scope.ServiceProvider.GetRequiredService<ICardService>().GetAsync(2, Token));
		Assert.Equal(("Add world", CardLane.Closed), (closed.Name, closed.Lane));

		IReadOnlyList<CardRound> merged = await harness.GetHistoryAsync(1);
		Assert.Equal("Work:Completed,Gate:Passed,Review:Approved,Merge:Outdated,Gate:Passed,Merge:Merged", RoundHistory.Describe(merged));
		Assert.Equal("Added the greeting", merged[0].Note);
		Assert.Contains("Write greeting.txt", merged[0].Briefing, StringComparison.Ordinal);
		Assert.All(merged, round => Assert.Null(round.LaunchMessage));
		Assert.Equal(2, (await harness.GetHistoryAsync(3)).Count);
		Assert.Equal(["Broken worker", "Reviewer", "Second worker", "Worker"], (await scope.ServiceProvider.GetRequiredService<IAgentService>().ListAsync(Token)).Select(agent => agent.Name).Order(StringComparer.Ordinal));
		Assert.All(board, card => Assert.Equal(CardChallenge.Never, card.Card.Challenge));
		Assert.Equal("Tests", Assert.Single(await scope.ServiceProvider.GetRequiredService<IGateService>().ListAsync(Token)).Name);
	}

	[Fact]
	public async Task MigrateAsync_OnAVersion1Database_KeepsEveryRowAndACopyFromBeforeTheUpdate()
	{
		await using ScratchFolder scratch = ScratchFolder.Create();
		string path = DatabaseFiles.PathIn(scratch.Folder);
		File.Copy(s_fixture, path);
		IReadOnlyDictionary<string, List<string>> before = await ReadRowsAsync(path);

		ResultAssert.Succeeded(await new SqliteProjectDatabase().MigrateAsync(scratch.Folder, Token));
		ResultAssert.Succeeded(await new SqliteProjectDatabase().MigrateAsync(scratch.Folder, Token));

		await using (ProjectDbContext context = ProjectDatabaseFile.Open(scratch.Folder))
		{
			Assert.Empty(await context.Database.GetPendingMigrationsAsync(Token));
			Assert.False(context.Database.HasPendingModelChanges(), "The model has changes no migration makes.");
			Assert.Equal(0, (await context.Instructions.SingleAsync(Token)).Version);
		}

		Assert.Equal((12, 4), (before["Rounds"].Count, before["Cards"].Count));
		await AssertHoldsAsync(before, path);
		string backup = Assert.Single(Directory.GetFiles(Path.Combine(scratch.Folder, "backups")));
		Assert.Equal($"pyxie-{ReleasedMigration}.db", Path.GetFileName(backup));
		await AssertHoldsAsync(before, backup);
		Assert.Equal([ReleasedMigration], await ReadAsync(backup, "SELECT MigrationId FROM __EFMigrationsHistory"));
	}

	[Fact]
	public async Task MigrateAsync_WhenARestoredCopyIsUpdatedAgain_KeepsTheEarlierCopy()
	{
		await using ScratchFolder scratch = ScratchFolder.Create();
		string path = DatabaseFiles.PathIn(scratch.Folder);
		File.Copy(s_fixture, path);
		ResultAssert.Succeeded(await new SqliteProjectDatabase().MigrateAsync(scratch.Folder, Token));
		File.Copy(s_fixture, path, overwrite: true);

		ResultAssert.Succeeded(await new SqliteProjectDatabase().MigrateAsync(scratch.Folder, Token));

		Assert.Equal([$"pyxie-{ReleasedMigration}-2.db", $"pyxie-{ReleasedMigration}.db"], Directory.GetFiles(Path.Combine(scratch.Folder, "backups")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
	}

	[Fact]
	public async Task MigrateAsync_WhenTheUpdateFails_LeavesTheProjectAsItWasAndSaysWhereTheCopyIs()
	{
		await using ScratchFolder scratch = ScratchFolder.Create();
		string path = DatabaseFiles.PathIn(scratch.Folder);
		File.Copy(s_fixture, path);
		await ExecuteAsync(path, "CREATE TABLE Instructions (Id INTEGER)");
		IReadOnlyDictionary<string, List<string>> before = await ReadRowsAsync(path);

		string error = ResultAssert.Failed(await new SqliteProjectDatabase().MigrateAsync(scratch.Folder, Token));

		Assert.Contains(Path.Combine(scratch.Folder, "backups", $"pyxie-{ReleasedMigration}.db"), error, StringComparison.Ordinal);
		await AssertHoldsAsync(before, path);
		Assert.DoesNotContain("LaunchMessage", await ReadAsync(path, "SELECT name FROM pragma_table_info('Rounds')"));
	}

	// Builds from the main branch after v1.0.0 recorded the schema up to the project instructions under a regenerated InitialCreate.
	[Fact]
	public async Task MigrateAsync_OnADatabaseWithTheRegeneratedInitialCreate_AdoptsItWithACopy()
	{
		await using ScratchFolder scratch = ScratchFolder.Create();
		string path = DatabaseFiles.PathIn(scratch.Folder);
		File.Copy(s_fixture, path);
		await using (ProjectDbContext earlier = ProjectDatabaseFile.Open(scratch.Folder))
		{
			await earlier.Database.MigrateAsync(InstructionsMigration, Token);
		}

		await ExecuteAsync(path, $"DELETE FROM __EFMigrationsHistory WHERE MigrationId <> '{ReleasedMigration}'; UPDATE __EFMigrationsHistory SET MigrationId = '{RegeneratedMigration}'; UPDATE Instructions SET Worker = 'My briefing', Version = 1");
		IReadOnlyDictionary<string, List<string>> before = await ReadRowsAsync(path);

		ResultAssert.Succeeded(await new SqliteProjectDatabase().MigrateAsync(scratch.Folder, Token));

		await using ProjectDbContext context = ProjectDatabaseFile.Open(scratch.Folder);
		Assert.Equal(context.Database.GetMigrations(), await context.Database.GetAppliedMigrationsAsync(Token));
		ProjectInstructions instructions = await context.Instructions.SingleAsync(Token);
		Assert.Equal("My briefing", instructions.Worker);
		Assert.Null(instructions.Challenger);
		Assert.Equal(InstructionTemplates.Default.Challenger, instructions.Effective().Templates.Challenger);
		await AssertHoldsAsync(before, path);
		string backup = Assert.Single(Directory.GetFiles(Path.Combine(scratch.Folder, "backups")));
		Assert.Equal([RegeneratedMigration], await ReadAsync(backup, "SELECT MigrationId FROM __EFMigrationsHistory"));
	}

	// Every row of every table, as the columns the table had, so an update may add columns and tables but change nothing that was there.
	private static async Task<IReadOnlyDictionary<string, List<string>>> ReadRowsAsync(string path)
	{
		Dictionary<string, List<string>> rows = [];
		foreach (string table in await ReadAsync(path, "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE '\\_\\_%' ESCAPE '\\' AND name NOT LIKE 'sqlite%'"))
		{
			rows[table] = await ReadRowsAsync(path, table, await ReadAsync(path, $"SELECT name FROM pragma_table_info('{table}')"));
			rows[$"{table} columns"] = await ReadAsync(path, $"SELECT name FROM pragma_table_info('{table}')");
		}

		return rows;
	}

	private static async Task AssertHoldsAsync(IReadOnlyDictionary<string, List<string>> expected, string path)
	{
		foreach ((string table, List<string> rows) in expected.Where(entry => !entry.Key.EndsWith(" columns", StringComparison.Ordinal)))
		{
			Assert.Equal(rows, await ReadRowsAsync(path, table, expected[$"{table} columns"]));
		}
	}

	private static Task<List<string>> ReadRowsAsync(string path, string table, IEnumerable<string> columns)
	{
		return ReadAsync(path, $"SELECT {string.Join(" || '|' || ", columns.Select(column => $"quote(\"{column}\")"))} FROM \"{table}\" ORDER BY rowid");
	}

	private static async Task<List<string>> ReadAsync(string path, string sql)
	{
		await using SqliteConnection connection = new(PyxieSqlite.ConnectionString(path));
		await connection.OpenAsync(Token);
		await using SqliteCommand command = connection.CreateCommand();
		command.CommandText = sql;
		await using SqliteDataReader reader = await command.ExecuteReaderAsync(Token);
		List<string> values = [];
		while (await reader.ReadAsync(Token))
		{
			values.Add(Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture) ?? string.Empty);
		}

		return values;
	}

	private static async Task ExecuteAsync(string path, string sql)
	{
		await using SqliteConnection connection = new(PyxieSqlite.ConnectionString(path));
		await connection.OpenAsync(Token);
		await using SqliteCommand command = connection.CreateCommand();
		command.CommandText = sql;
		await command.ExecuteNonQueryAsync(Token);
	}
}
