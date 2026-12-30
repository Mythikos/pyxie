using Pyxie.Data.Entities;
using Pyxie.Data.Projects;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Results;
using Pyxie.Runtime.Git;

namespace Pyxie.Runtime.Projects;

/// <summary>Opens the project of a local repository by the repository's folder, so Pyxie can be started on a repository in one step: a repository no project came from is imported first.</summary>
public sealed class StartupRepository
{
	private readonly IProjectCatalog _catalog;
	private readonly OpenProject _openProject;
	private readonly ProjectSetupService _setup;
	private readonly ProjectSessions _sessions;

	/// <summary>Initializes a new instance of the <see cref="StartupRepository"/> class.</summary>
	/// <param name="catalog">Lists the projects and the sources they came from.</param>
	/// <param name="openProject">The open project.</param>
	/// <param name="setup">Imports a repository no project came from.</param>
	/// <param name="sessions">Opens and closes projects.</param>
	public StartupRepository(IProjectCatalog catalog, OpenProject openProject, ProjectSetupService setup, ProjectSessions sessions)
	{
		_catalog = catalog;
		_openProject = openProject;
		_setup = setup;
		_sessions = sessions;
	}

	/// <summary>Opens the newest project imported from a repository, or imports the repository when there is none. Another project that is open is closed; when the import then fails, it is opened again.</summary>
	/// <param name="folder">The full path of a folder in the repository's working copy.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>Success once the repository's project is open, or why it could not be opened or imported.</returns>
	public async Task<ServiceResult> OpenAsync(string folder, CancellationToken cancellationToken)
	{
		ServiceResult<string> worktree = await _setup.FindWorktreeAsync(folder, cancellationToken);
		if (!worktree.Succeeded || worktree.Value is not string top)
		{
			return ServiceResult.Failure(worktree.Error ?? "The repository folder could not be opened.");
		}

		StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
		string source = GitUrl.DisplaySource(top);
		Project? existing = (await _catalog.ListAsync(cancellationToken)).Where(project => string.Equals(project.Source, source, comparison)).MaxBy(project => project.Id);
		if (existing is not null)
		{
			ServiceResult<Project> opened = await _sessions.OpenAsync(existing.Id, cancellationToken);

			return opened.Succeeded ? ServiceResult.Success() : ServiceResult.Failure(opened.Error ?? "The project could not be opened.");
		}

		Project? previous = _openProject.Current;
		if (previous is not null)
		{
			ServiceResult closed = await _sessions.CloseAsync(previous.Id, cancellationToken);
			if (!closed.Succeeded)
			{
				return closed;
			}
		}

		ServiceResult<Repository> imported = await _setup.ImportFolderAsync(top, cancellationToken);
		if (imported.Succeeded)
		{
			return ServiceResult.Success();
		}

		if (previous is not null)
		{
			await _sessions.OpenAsync(previous.Id, cancellationToken);
		}

		return ServiceResult.Failure(imported.Error ?? "The repository could not be imported.");
	}
}
