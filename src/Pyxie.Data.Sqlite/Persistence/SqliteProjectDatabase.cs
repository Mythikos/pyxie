using System.Globalization;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Pyxie.Data.Persistence;
using Pyxie.Data.Projects;
using Pyxie.Data.Services.Results;

namespace Pyxie.Data.Sqlite.Persistence;

/// <summary>Creates and upgrades the SQLite database in a project's folder with this assembly's project migrations.</summary>
public sealed class SqliteProjectDatabase : IProjectDatabase
{
	private const int SqliteCorrupt = 11;
	private const int SqliteNotADatabase = 26;
	private const string BackupsFolder = "backups";

	// Builds between v1.0.0 and v1.1 regenerated v1.0.0's InitialCreate with the schema that AddProjectInstructions now adds to it, so a database made by one is where that migration leaves it but records a migration this build does not have.
	private const string ReleasedInitialCreate = "20261119015722_InitialCreate";
	private const string RegeneratedInitialCreate = "20261121085826_InitialCreate";
	private const string AddProjectInstructions = "20261229155603_AddProjectInstructions";

	/// <inheritdoc/>
	public async Task<ServiceResult> MigrateAsync(string folder, CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		string? backup = null;
		try
		{
			// SQLite creates the file but not the folders above it.
			Directory.CreateDirectory(folder);

			DbContextOptionsBuilder<ProjectDbContext> builder = new();
			string path = DatabaseFiles.PathIn(folder);
			bool exists = new FileInfo(path) is { Exists: true, Length: > 0 };
			PyxieSqlite.ConfigureProject(builder, PyxieSqlite.ConnectionString(path));
			await using ProjectDbContext context = new(builder.Options);
			List<string> applied = [.. await context.Database.GetAppliedMigrationsAsync(cancellationToken)];
			bool isRegenerated = applied is [RegeneratedInitialCreate];
			// A database a newer or unreleased build changed must not be changed by this one, even when all of this build's migrations are already recorded too.
			if (!isRegenerated && applied.Except(context.Database.GetMigrations(), StringComparer.Ordinal).Any())
			{
				return ServiceResult.Failure("This project's database was created by a different build of Pyxie. Use that build to export its settings, or remove the project and import its repository again.");
			}

			if (exists && (isRegenerated || (await context.Database.GetPendingMigrationsAsync(cancellationToken)).Any()))
			{
				backup = await BackUpAsync(folder, path, applied.LastOrDefault(), cancellationToken);
			}

			if (isRegenerated)
			{
				await RecordReleasedMigrationsAsync(context, cancellationToken);
			}

			await context.Database.MigrateAsync(cancellationToken);

			return ServiceResult.Success();
		}
		catch (SqliteException exception) when (exception.SqliteErrorCode is SqliteCorrupt or SqliteNotADatabase)
		{
			return ServiceResult.Failure("The project's database is damaged or is not a SQLite database. Restore a backup, or remove the project and import its repository again.");
		}
		catch (Exception exception) when (exception is SqliteException or IOException or UnauthorizedAccessException)
		{
			return ServiceResult.Failure($"The project's database could not be read or updated: {exception.Message} Check access to the project folder and try again.{(backup is null ? string.Empty : $" A copy from before the update is in {backup}.")}");
		}
	}

	// SQLite's own backup, so what a write-ahead log still holds is in the copy. The copy gets its name once it is whole, and an earlier copy is never replaced.
	private static async Task<string> BackUpAsync(string folder, string path, string? lastMigration, CancellationToken cancellationToken)
	{
		string backups = Path.Combine(folder, BackupsFolder);
		Directory.CreateDirectory(backups);
		string name = $"pyxie-{lastMigration ?? "unversioned"}";
		string backup = Path.Combine(backups, $"{name}.db");
		for (int copy = 2; File.Exists(backup); copy++)
		{
			backup = Path.Combine(backups, string.Create(CultureInfo.InvariantCulture, $"{name}-{copy}.db"));
		}

		string partial = $"{backup}.part";
		File.Delete(partial);
		await using (SqliteConnection source = new(PyxieSqlite.ConnectionString(path)))
		await using (SqliteConnection destination = new(PyxieSqlite.ConnectionString(partial)))
		{
			await source.OpenAsync(cancellationToken);
			await destination.OpenAsync(cancellationToken);
			source.BackupDatabase(destination);
		}

		File.Move(partial, backup);

		return backup;
	}

	private static async Task RecordReleasedMigrationsAsync(ProjectDbContext context, CancellationToken cancellationToken)
	{
		await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);
		await context.Database.ExecuteSqlAsync($"INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") SELECT {ReleasedInitialCreate}, \"ProductVersion\" FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = {RegeneratedInitialCreate}", cancellationToken);
		await context.Database.ExecuteSqlAsync($"UPDATE \"__EFMigrationsHistory\" SET \"MigrationId\" = {AddProjectInstructions} WHERE \"MigrationId\" = {RegeneratedInitialCreate}", cancellationToken);
		await transaction.CommitAsync(cancellationToken);
	}
}
