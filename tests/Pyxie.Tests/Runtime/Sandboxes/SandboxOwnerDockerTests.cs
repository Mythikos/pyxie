using System.Globalization;

using Pyxie.Runtime.Processes;
using Pyxie.Runtime.Sandboxes;

using Xunit;

namespace Pyxie.Tests.Runtime.Sandboxes;

/// <summary>On a Linux host the output folder belongs to whoever runs Pyxie, and the sandbox's user has to write to it without ever being root. Docker Desktop hides the owner of a mounted host folder, so these tests stand a volume in for the folder, whose owner is real on every host.</summary>
[Collection(DockerSandboxCollection.Name)]
public sealed class SandboxOwnerDockerTests
{
	private const string Everything = "set -e; id -u; mkdir -p /pyxie/out/made /home/node/made /work/made; touch /pyxie/out/made/file /home/node/kept /work/kept; rm -r /pyxie/out/media; stat -c %u /pyxie/out/made/file /home/node /work /home/node/kept /work/kept";

	private readonly DockerImageFixture _image;

	public SandboxOwnerDockerTests(DockerImageFixture image)
	{
		_image = image;
	}

	[Theory(Skip = DockerTestSwitch.NeedsDocker, SkipUnless = nameof(DockerTestSwitch.IsOn), SkipType = typeof(DockerTestSwitch), Timeout = Orchestration.RuntimeTestTimeouts.TestMilliseconds)]
	[InlineData(0, 1000)]
	[InlineData(501, 501)]
	[InlineData(1000, 1000)]
	[InlineData(1001, 1001)]
	[InlineData(200_000, 200_000)]
	public async Task OutputFolderOfAnyUser_IsWritableByTheSandboxUserAndItsFilesBelongToThatUser(int owner, int expected)
	{
		await using DockerSandboxRig rig = new(_image);
		string output = await CreateVolumeAsync(rig, "out");
		string input = await CreateVolumeAsync(rig, "in");
		string work = await CreateVolumeAsync(rig, "work");
		string home = await CreateVolumeAsync(rig, "home");
		await rig.Docker.RunCheckedAsync("run", "--rm", "--user", "root", "--entrypoint", "sh", "--mount", $"type=volume,source={output},target=/pyxie/out", rig.Image, "-c", string.Create(CultureInfo.InvariantCulture, $"chown {owner}:{owner} /pyxie/out && chmod 755 /pyxie/out"));

		// The second sandbox stands for a later round: a new container on the same folder and volumes.
		for (int round = 1; round <= 2; round++)
		{
			string name = await StartAsync(rig, output, input, work, home);
			ProcessResult result = await rig.Docker.RunAsync("exec", "--user", "node", name, "sh", "-c", Everything);

			Assert.True(result.Succeeded, result.Output);
			Assert.All(result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), id => Assert.Equal(expected.ToString(CultureInfo.InvariantCulture), id));
			await rig.Docker.RunCheckedAsync("rm", "--force", name);
		}
	}

	[Fact(Skip = DockerTestSwitch.NeedsDocker, SkipUnless = nameof(DockerTestSwitch.IsOn), SkipType = typeof(DockerTestSwitch), Timeout = Orchestration.RuntimeTestTimeouts.TestMilliseconds)]
	public async Task OutputFolderNobodyCanWriteTo_StopsTheSandboxWithTheReason()
	{
		await using DockerSandboxRig rig = new(_image);
		string output = await CreateVolumeAsync(rig, "out");
		string input = await CreateVolumeAsync(rig, "in");

		ProcessResult result = await rig.Docker.RunAsync("run", "--rm", "--cap-add", "NET_ADMIN", "--user", "root", "--mount", $"type=volume,source={output},target=/pyxie/out,readonly", "--mount", $"type=volume,source={input},target=/pyxie/in,readonly", rig.Image);

		Assert.False(result.Succeeded, "A sandbox whose output has nowhere to go must not start.");
		Assert.Contains("cannot write to its output folder", result.Output, StringComparison.Ordinal);
	}

	private static async Task<string> CreateVolumeAsync(DockerSandboxRig rig, string name)
	{
		return await rig.Docker.RunCheckedAsync("volume", "create", "--label", $"{SandboxNames.ProjectLabel}={rig.ProjectKey}", SandboxNames.Volume(rig.ProjectKey, 1, name));
	}

	private static async Task<string> StartAsync(DockerSandboxRig rig, string output, string input, string work, string home)
	{
		string name = SandboxNames.Container(rig.ProjectKey, 1, SandboxRole.Worker);
		await rig.Docker.RunCheckedAsync("run", "--detach", "--name", name, "--label", $"{SandboxNames.ProjectLabel}={rig.ProjectKey}", "--cap-add", "NET_ADMIN", "--cap-add", "NET_RAW", "--security-opt", "no-new-privileges", "--user", "root", "--mount", $"type=volume,source={output},target=/pyxie/out", "--mount", $"type=volume,source={input},target=/pyxie/in,readonly", "--mount", $"type=volume,source={work},target=/work", "--mount", $"type=volume,source={home},target=/home/node", rig.Image);
		for (int attempt = 0; attempt < 100 && !(await rig.Docker.RunAsync("exec", name, "test", "-f", "/run/pyxie-ready")).Succeeded; attempt++)
		{
			await Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);
		}

		Assert.True((await rig.Docker.RunAsync("exec", name, "test", "-f", "/run/pyxie-ready")).Succeeded, (await rig.Docker.RunAsync("logs", name)).Output);

		return name;
	}
}
