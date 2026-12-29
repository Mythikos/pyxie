using Microsoft.Extensions.DependencyInjection;

using Pyxie.Data.Entities;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Results;
using Pyxie.Runtime.Projects;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Projects;

/// <summary>Pyxie started on a repository opens that repository's project, importing it only the first time.</summary>
public sealed class StartupRepositoryTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact]
	public async Task OpenAsync_ForANewRepository_ImportsItAndOpensTheSameProjectAfterThat()
	{
		await using TempGitRepository first = await TempGitRepository.CreateAsync();
		await using TempGitRepository second = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new();

		ResultAssert.Succeeded(await OpenAsync(harness, first.Folder));
		int firstId = OpenId(harness);
		ResultAssert.Succeeded(await OpenAsync(harness, second.Folder));
		int secondId = OpenId(harness);
		ResultAssert.Succeeded(await OpenAsync(harness, first.Folder));

		Assert.NotEqual(firstId, secondId);
		Assert.Equal(firstId, OpenId(harness));
		Assert.Equal(2, (await ListAsync(harness)).Count);
	}

	[Fact]
	public async Task OpenAsync_ForAFolderThatCannotBeImported_SaysWhyAndKeepsTheOpenProject()
	{
		await using TempGitRepository source = await TempGitRepository.CreateAsync();
		await using RuntimeHarness harness = new();
		ResultAssert.Succeeded(await OpenAsync(harness, source.Folder));
		int open = OpenId(harness);

		string error = ResultAssert.Failed(await OpenAsync(harness, Path.Combine(source.Folder, "missing")));

		Assert.Contains("does not exist", error, StringComparison.Ordinal);
		Assert.Equal(open, OpenId(harness));
		Assert.Single(await ListAsync(harness));
	}

	private static int OpenId(RuntimeHarness harness)
	{
		return Assert.IsType<Project>(harness.OpenProject.Current).Id;
	}

	private static async Task<ServiceResult> OpenAsync(RuntimeHarness harness, string folder)
	{
		await using AsyncServiceScope scope = harness.CreateScope();

		return await scope.ServiceProvider.GetRequiredService<StartupRepository>().OpenAsync(folder, Token);
	}

	private static async Task<IReadOnlyList<Project>> ListAsync(RuntimeHarness harness)
	{
		await using AsyncServiceScope scope = harness.CreateScope();

		return await scope.ServiceProvider.GetRequiredService<IProjectCatalog>().ListAsync(Token);
	}
}
