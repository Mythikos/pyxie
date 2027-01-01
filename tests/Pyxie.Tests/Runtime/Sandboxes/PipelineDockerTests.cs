using Microsoft.Extensions.DependencyInjection;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.ReadModels;
using Pyxie.Runtime.Sandboxes;
using Pyxie.Runtime.Workspaces;
using Pyxie.Tests.Runtime.Orchestration;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Sandboxes;

/// <summary>A card's whole run, from the Queue to Complete, with the real pipeline in real Docker sandboxes and the fake harness as its agents. On a Linux host whoever runs this test is the user Pyxie runs as, so running it as root and as a user whose id is not the image's 1000 covers both ways the output folder can belong to someone else (see <see cref="SandboxOwnerDockerTests"/>, which covers the ids on any host).</summary>
[Collection(DockerSandboxCollection.Name)]
public sealed class PipelineDockerTests
{
	private const string HarnessInRepository = "tools/Pyxie.FakeHarness.dll";
	private const string ScriptInRepository = "tools/runs.txt";
	private const string ProofMarker = "proof-marker";

	// The project's image is built inside the test, and its .NET runtime is downloaded the first time.
	private const int TestMilliseconds = 900_000;

	private static readonly TimeSpan s_wait = TimeSpan.FromMinutes(14);

	private static readonly string s_dockerfile = """
		ARG PYXIE_BASE
		FROM ${PYXIE_BASE}
		COPY --from=mcr.microsoft.com/dotnet/runtime:10.0 /usr/share/dotnet /usr/share/dotnet
		RUN ln -s /usr/share/dotnet/dotnet /usr/local/bin/dotnet
		ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1

		""";

	private readonly DockerImageFixture _image;

	public PipelineDockerTests(DockerImageFixture image)
	{
		_image = image;
	}

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	// The first work round fails the gate, so the card goes through the worker's kept sandbox twice. The worker publishes a file and leaves folders and files only its own user may open, which Pyxie has to read and then delete. The challenger attaches a proof file, and the reviewer, which runs both the review and the proof check, dismisses the finding only when that file was handed in to it.
	[Fact(Skip = DockerTestSwitch.NeedsDocker, SkipUnless = nameof(DockerTestSwitch.IsOn), SkipType = typeof(DockerTestSwitch), Timeout = TestMilliseconds)]
	public async Task Card_WorkedByTheFakeHarness_WritesItsOutputAndReachesComplete()
	{
		Assert.NotEmpty(_image.Image);
		await using TempGitRepository source = await CreateSourceAsync();
		await using RuntimeHarness harness = new(useDocker: true);
		await harness.ConnectRepositoryAsync(source);
		string projectFolder = harness.ProjectFolder;
		string projectKey = SandboxNames.ProjectKey(projectFolder);
		using DockerProcess docker = new();

		try
		{
			await UseDockerfileAsync(harness);
			Agent worker = await harness.AddAgentAsync(new AgentInput("Worker", HarnessKind.Other, "sh", $"-c \"umask 077 && dotnet {HarnessInRepository} --script {ScriptInRepository} && mkdir /pyxie/out/private && touch /pyxie/out/private/file && pyxie-attach first.txt\"", CanWork: true, CanReview: false));
			Agent reviewer = await harness.AddAgentAsync(new AgentInput("Reviewer", HarnessKind.Other, "sh", $"-c \"if test \\\"$1\\\" = Review; then dotnet {HarnessInRepository} --outcome approved; else grep -rq {ProofMarker} /pyxie/in/media && dotnet {HarnessInRepository} --outcome dismissed --note checked; fi\" sh {{STAGE}}", CanWork: false, CanReview: true));
			await harness.AddAgentAsync(new AgentInput("Challenger", HarnessKind.Other, "sh", $"-c \"echo {ProofMarker} > proof.txt && pyxie-attach proof.txt && dotnet {HarnessInRepository} --outcome challenged --note broken --proof proof.txt\"", CanWork: false, CanReview: false, CanChallenge: true));
			await harness.AddGateAsync(new GateInput("Second file", "test", "-f second.txt", TimeoutMinutes: 5, IsEnabled: true));
			WorkCard card = await harness.AddCardAsync("Write two files", worker, reviewer);

			await harness.StartPipelineAsync();
			BoardCard finished = await harness.WaitForCardAsync(card.Id, found => found.Card.Lane == CardLane.Complete || found.Card.State == CardState.Error, "the card to finish", s_wait);

			IReadOnlyList<CardRound> rounds = await harness.GetHistoryAsync(card.Id);
			Assert.True(finished.Card.Lane == CardLane.Complete, string.Join(Environment.NewLine, rounds.Select(round => $"{round.Kind} {round.Outcome}: {round.Note}")));
			Assert.Equal("Work:Completed,Gate:Failed,Work:Completed,Gate:Passed,Review:Approved,Challenge:Challenged,ProofCheck:Dismissed,Merge:Merged", RoundHistory.Describe(rounds));
			Assert.Equal("one", await harness.Clone.ReadFileAtAsync(TempGitRepository.MainBranch, "first.txt"));
			Assert.Equal("two", await harness.Clone.ReadFileAtAsync(TempGitRepository.MainBranch, "second.txt"));

			await using (ProjectDbContext context = harness.ContextFactory.CreateDbContext())
			{
				Assert.Equal(["first.txt", "first.txt", "proof.txt"], context.MediaFiles.Where(file => file.CardId == card.Id).Select(file => file.Name).OrderBy(name => name).ToList());
			}

			await harness.WaitUntilAsync(() => Task.FromResult(!Directory.Exists(WorkspaceLayout.CardSandboxesFolder(projectFolder, card.Id))), "the finished card's sandbox folders to be deleted");
			await harness.StopOrchestratorAsync();
		}
		finally
		{
			await harness.StopOrchestratorAsync();
			await docker.RemoveProjectAsync(projectKey);
		}
	}

	private static async Task UseDockerfileAsync(RuntimeHarness harness)
	{
		await using AsyncServiceScope scope = harness.CreateScope();
		ISandboxSettingsService settings = scope.ServiceProvider.GetRequiredService<ISandboxSettingsService>();
		SandboxSettings current = await settings.GetAsync(Token);
		ResultAssert.Succeeded(await settings.SaveAsync(new SandboxSettingsInput(s_dockerfile), current.Version, Token));
	}

	// The sandbox sees nothing of the host but the repository, so the harness is in it.
	private static async Task<TempGitRepository> CreateSourceAsync()
	{
		TempGitRepository source = await TempGitRepository.CreateAsync();
		string tools = Path.Combine(source.Folder, "tools");
		Directory.CreateDirectory(tools);
		foreach (string file in new[] { FakeHarnessAgent.DllPath, Path.ChangeExtension(FakeHarnessAgent.DllPath, ".runtimeconfig.json") })
		{
			File.Copy(file, Path.Combine(tools, Path.GetFileName(file)));
		}

		await source.WriteFileAsync(ScriptInRepository, "--write first.txt=one --note first\n--write second.txt=two --note second\n");
		await source.WriteFileAsync(".gitignore", "*.count\n");
		await source.CommitAsync("Add the fake harness");

		return source;
	}
}
