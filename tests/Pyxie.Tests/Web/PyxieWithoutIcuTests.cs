using System.Diagnostics;
using System.Net;

using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Web;

/// <summary>Pyxie itself, started as its own process on a repository the way <c>start.sh</c> starts it on a Linux machine without ICU, where .NET knows no culture's data.</summary>
public sealed class PyxieWithoutIcuTests
{
	private const string ListeningText = "Now listening on: ";

	[Fact]
	public async Task EveryPage_WithARepositoryOpenAndNoIcu_IsServed()
	{
		using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		limit.CancelAfter(TimeSpan.FromMinutes(2));
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		string root = TempFolder.Create("pyxie-start");
		ProcessStartInfo start = new("dotnet")
		{
			WorkingDirectory = AppContext.BaseDirectory,
			RedirectStandardOutput = true,
			UseShellExecute = false,
			CreateNoWindow = true,
		};
		start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Pyxie.Web.dll"));
		start.ArgumentList.Add("--urls=http://127.0.0.1:0");
		start.ArgumentList.Add($"--Workspace:Root={root}");
		start.ArgumentList.Add($"--Workspace:Repository={repository.Folder}");
		start.Environment["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"] = "1";
		start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
		using Process pyxie = Assert.IsType<Process>(Process.Start(start));
		try
		{
			string address = await ReadAddressAsync(pyxie.StandardOutput, limit.Token);
			_ = pyxie.StandardOutput.ReadToEndAsync(CancellationToken.None);
			using HttpClient client = new() { BaseAddress = new Uri(address) };

			foreach (string page in new[] { "/", "/repository", "/settings" })
			{
				using HttpResponseMessage response = await client.GetAsync(page, limit.Token);
				Assert.Equal((page, HttpStatusCode.OK), (page, response.StatusCode));
				Assert.Contains(Path.GetFileName(repository.Folder), await response.Content.ReadAsStringAsync(limit.Token), StringComparison.OrdinalIgnoreCase);
			}
		}
		finally
		{
			pyxie.Kill(entireProcessTree: true);
			await pyxie.WaitForExitAsync(CancellationToken.None);
			await TempFolder.DeleteAsync(root);
		}
	}

	private static async Task<string> ReadAddressAsync(StreamReader output, CancellationToken cancellationToken)
	{
		List<string> lines = [];
		while (await output.ReadLineAsync(cancellationToken) is string line)
		{
			lines.Add(line);
			int at = line.IndexOf(ListeningText, StringComparison.Ordinal);
			if (at >= 0)
			{
				return line[(at + ListeningText.Length)..].Trim();
			}
		}

		throw new InvalidOperationException($"Pyxie ended before it listened: {string.Join(Environment.NewLine, lines)}");
	}
}
