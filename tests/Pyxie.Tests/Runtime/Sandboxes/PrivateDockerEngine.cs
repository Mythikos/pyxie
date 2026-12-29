using System.Diagnostics;

using Pyxie.Data.Services.Results;
using Pyxie.Runtime.Processes;
using Pyxie.Runtime.Sandboxes;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Sandboxes;

/// <summary>A real container engine that only one test class uses, run in a container on the machine's own engine, with Pyxie's base image copied into it. An engine with the containerd image store works out which layers a step of its build cache stands for the first time anything reads the cache, and keeps the answer. When that is before the build has made the step's layer, the engine is wrong for good about whether an image uses the step. On the machine's engine that can happen at any time: its own cleanup reads the cache after every build, and so does an open Docker Desktop window. Here the cleanup is off and nobody else reads the cache, so what the engine says is right. It listens on this machine only, and takes only the certificate it made for the test.</summary>
public sealed class PrivateDockerEngine : IAsyncLifetime
{
	private const string EngineImage = "docker:29.10.2-dind";
	private const string Start = """mkdir -p /etc/docker && echo '{"builder":{"gc":{"enabled":false}}}' > /etc/docker/daemon.json && exec dockerd-entrypoint.sh""";

	private static readonly TimeSpan s_startTimeout = TimeSpan.FromMinutes(1);

	private readonly DockerImageFixture _image;
	private readonly ProcessRunner _runner = new(TimeProvider.System);
	private readonly DockerProcess _host = new();
	private string _folder = string.Empty;
	private string _container = string.Empty;
	private DockerProcess? _docker;
	private DockerImages? _images;

	/// <summary>Initializes a new instance of the <see cref="PrivateDockerEngine"/> class.</summary>
	/// <param name="image">The collection's image, whose build makes sure the machine has Pyxie's base image.</param>
	public PrivateDockerEngine(DockerImageFixture image)
	{
		_image = image;
	}

	/// <summary>Gets the docker command line for this engine.</summary>
	public DockerProcess Docker => _docker ?? throw new InvalidOperationException("The engine was not started.");

	/// <inheritdoc/>
	public async ValueTask InitializeAsync()
	{
		if (!DockerTestSwitch.IsOn)
		{
			return;
		}

		Assert.NotEmpty(_image.Image);
		_folder = TempFolder.Create("pyxie-deng");
		_container = $"pyxie-test-engine-{SandboxNames.ProjectKey(_folder)}";
		await _host.RunCheckedAsync("run", "--detach", "--privileged", "--name", _container, "--publish", "127.0.0.1::2376", "--entrypoint", "sh", EngineImage, "-c", Start);
		await WaitUntilItAnswersAsync();

		string certificates = Path.Combine(_folder, "certificates");
		await _host.RunCheckedAsync("cp", $"{_container}:/certs/client", certificates);
		Dictionary<string, string> environment = new(StringComparer.Ordinal)
		{
			["DOCKER_HOST"] = $"tcp://{await _host.RunCheckedAsync("port", _container, "2376/tcp")}",
			["DOCKER_TLS_VERIFY"] = "1",
			["DOCKER_CERT_PATH"] = certificates,
		};
		_docker = new DockerProcess(environment);
		_images = new DockerImages(new DockerCli(_runner, environment));

		string saved = Path.Combine(_folder, "base.tar");
		await _host.RunCheckedAsync("image", "save", "--output", saved, DockerImages.BaseTag);
		await _docker.RunCheckedAsync("image", "load", "--input", saved);
		File.Delete(saved);
	}

	/// <summary>Builds a project's image on this engine with Pyxie's own image builder, failing the test with the build's log when it cannot be built.</summary>
	/// <param name="projectKey">The project's key.</param>
	/// <param name="dockerfile">The Dockerfile.</param>
	/// <param name="cancellationToken">A token to cancel the build.</param>
	/// <returns>The image's tag.</returns>
	public async Task<string> BuildImageAsync(string projectKey, string dockerfile, CancellationToken cancellationToken)
	{
		DockerImages images = _images ?? throw new InvalidOperationException("The engine was not started.");
		string log = Path.Combine(_folder, $"{projectKey}.log");
		ServiceResult<string> result = await images.EnsureAsync(new SandboxImageRequest(projectKey, dockerfile, Rebuild: false, log), cancellationToken);
		Assert.True(result.Succeeded && result.Value is not null, $"{result.Error}\n{(File.Exists(log) ? await File.ReadAllTextAsync(log, cancellationToken) : string.Empty)}");

		return result.Value;
	}

	/// <inheritdoc/>
	public async ValueTask DisposeAsync()
	{
		if (_container.Length > 0)
		{
			await _host.RunAsync("rm", "--force", "--volumes", _container);
		}

		_docker?.Dispose();
		_host.Dispose();
		_runner.Dispose();
		if (_folder.Length > 0)
		{
			await TempFolder.DeleteAsync(_folder);
		}
	}

	private async Task WaitUntilItAnswersAsync()
	{
		Stopwatch waited = Stopwatch.StartNew();
		while (!(await _host.RunAsync("exec", _container, "docker", "--host", "unix:///var/run/docker.sock", "version")).Succeeded)
		{
			Assert.True(waited.Elapsed < s_startTimeout, $"The test's own engine did not start: {(await _host.RunAsync("logs", "--tail", "20", _container)).Output}");
			await Task.Delay(TimeSpan.FromMilliseconds(500));
		}
	}
}
