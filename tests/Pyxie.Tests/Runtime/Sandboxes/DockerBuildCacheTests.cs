using Pyxie.Runtime.Sandboxes;
using Pyxie.Tests.Runtime.Orchestration;

using Xunit;

namespace Pyxie.Tests.Runtime.Sandboxes;

/// <summary>How <see cref="DockerImages"/> picks and prunes Pyxie's build cache, against the cache of a real engine of their own (<see cref="PrivateDockerEngine"/>) and what <c>docker buildx du --format json</c> really prints. The steps of a test image are its own: a <c>RUN</c> with Pyxie's shell, a <c>WORKDIR</c>, and a <c>RUN</c> with a shell of the image's own, the last two recording no Pyxie shell. Only the test image's own entries are ever pruned, because the tests share the engine.</summary>
[Collection(DockerSandboxCollection.Name)]
public sealed class DockerBuildCacheTests : IClassFixture<PrivateDockerEngine>
{
	private readonly PrivateDockerEngine _engine;

	public DockerBuildCacheTests(PrivateDockerEngine engine)
	{
		_engine = engine;
	}

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact(Skip = DockerTestSwitch.NeedsDocker, SkipUnless = nameof(DockerTestSwitch.IsOn), SkipType = typeof(DockerTestSwitch), Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task UnusedBuildCache_StepsOfAnImageThatIsThere_AreNotPicked()
	{
		string projectKey = Guid.NewGuid().ToString("N")[..12];
		string word = $"pyxie-test-cache-in-use-{projectKey}";
		await _engine.BuildImageAsync(projectKey, Dockerfile(word), Token);

		IReadOnlyList<BuildCacheEntry> cache = await CacheAsync(word);

		IReadOnlyList<string> steps = StepsOf(cache, word);
		Assert.Equal(3, steps.Count);
		Assert.Empty(DockerImages.UnusedBuildCache(cache).Intersect(steps));
	}

	[Fact(Skip = DockerTestSwitch.NeedsDocker, SkipUnless = nameof(DockerTestSwitch.IsOn), SkipType = typeof(DockerTestSwitch), Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task UnusedBuildCache_StepsOfARemovedImage_AreAllPickedAndOnePruneRemovesThem()
	{
		string projectKey = Guid.NewGuid().ToString("N")[..12];
		string word = $"pyxie-test-cache-removed-{projectKey}";
		string tag = await _engine.BuildImageAsync(projectKey, Dockerfile(word), Token);
		await _engine.Docker.RunCheckedAsync("image", "rm", tag);

		IReadOnlyList<BuildCacheEntry> cache = await CacheAsync(word);
		IReadOnlyList<string> steps = StepsOf(cache, word);
		IReadOnlyList<string> picked = [.. DockerImages.UnusedBuildCache(cache).Where(steps.Contains)];

		Assert.Equal(3, steps.Count);
		Assert.Equal(steps.Order(StringComparer.Ordinal), picked.Order(StringComparer.Ordinal));
		Assert.Single(DockerImages.PruneFilters(picked, int.MaxValue));

		await _engine.Docker.RunCheckedAsync("builder", "prune", "--force", "--filter", DockerImages.PruneFilters(picked, int.MaxValue)[0]);

		Assert.Empty(StepsOf(await CacheAsync(word), word));
	}

	// A step with Pyxie's shell, then two that record none: a WORKDIR, and a step run with a shell the image sets itself.
	private static string Dockerfile(string word)
	{
		return $"ARG PYXIE_BASE\nFROM ${{PYXIE_BASE}}\nRUN echo {word} > /pyxie-test-word\nWORKDIR /{word}\nSHELL [\"/bin/sh\", \"-c\"]\nRUN echo {word} > /pyxie-test-other-shell\n";
	}

	// The entries that name the word, which are the test image's whole chain: its first step is run with Pyxie's shell and names the word, and the other two are built on it and name it too. The whole cache of a busy machine is more than the test's docker command keeps.
	private async Task<IReadOnlyList<BuildCacheEntry>> CacheAsync(string word)
	{
		return DockerImages.ParseBuildCache(await _engine.Docker.RunCheckedAsync("buildx", "du", "--format", "json", "--filter", $"description~=\"{word}\""));
	}

	private static IReadOnlyList<string> StepsOf(IReadOnlyList<BuildCacheEntry> cache, string word)
	{
		return [.. cache.Where(entry => entry.Description.Contains(word, StringComparison.Ordinal)).Select(entry => entry.Id)];
	}
}
