using System.Text;

using Pyxie.Runtime.Processes;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Processes;

/// <summary>A process that is kept for many requests ends with its caller, or when its time is over, and a read never waits longer than that.</summary>
public sealed class ProcessSessionTests
{
	private static CancellationToken Token => TestContext.Current.CancellationToken;

	// Waits for a line on its input for as long as it has one.
	private static ProcessRequest Waiting(TempGitRepository repository)
	{
		return new ProcessRequest("git", ["cat-file", "--batch-check"], repository.Folder);
	}

	private static ProcessSession Start(ProcessRunner runner, ProcessRequest request)
	{
		ProcessSession? session = runner.TryStart(request, out string? problem);
		Assert.Null(problem);

		return session ?? throw new InvalidOperationException("The process did not start.");
	}

	[Fact]
	public async Task Session_AnswersOneRequestAfterAnother()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		using ProcessRunner runner = new(TimeProvider.System);
		await using ProcessSession session = Start(runner, Waiting(repository));
		using StreamReader answers = new(session.Output, leaveOpen: true);

		foreach (string name in new[] { "one", "two" })
		{
			await session.Input.WriteAsync(Encoding.ASCII.GetBytes($"{name}\n"), Token);
			await session.Input.FlushAsync(Token);
			Assert.Equal($"{name} missing", await answers.ReadLineAsync(Token).AsTask().WithinLimitAsync());
		}

		Assert.False(session.IsTimedOut);
	}

	[Fact]
	public async Task Session_WhenItsTimeIsOver_EndsItsOutput()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		using ProcessRunner runner = new(TimeProvider.System);
		await using ProcessSession session = Start(runner, Waiting(repository) with { Timeout = TimeSpan.FromMilliseconds(200) });

		Assert.Equal(0, await session.Output.ReadAsync(new byte[10], Token).AsTask().WithinLimitAsync());
		Assert.True(session.IsTimedOut);
	}

	[Fact]
	public async Task Session_WhenKilled_EndsItsOutput()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		using ProcessRunner runner = new(TimeProvider.System);
		await using ProcessSession session = Start(runner, Waiting(repository));
		Task<int> reading = session.Output.ReadAsync(new byte[10], Token).AsTask();

		session.Kill();

		Assert.Equal(0, await reading.WithinLimitAsync());
	}

	[Fact]
	public async Task TryStart_OfACommandThatIsNotThere_SaysWhy()
	{
		await using TempGitRepository repository = await TempGitRepository.CreateAsync();
		using ProcessRunner runner = new(TimeProvider.System);

		Assert.Null(runner.TryStart(new ProcessRequest("pyxie-no-such-command", [], repository.Folder), out string? problem));
		Assert.Contains("pyxie-no-such-command", problem, StringComparison.Ordinal);
	}
}
