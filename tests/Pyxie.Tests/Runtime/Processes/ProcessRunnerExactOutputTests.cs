using System.Diagnostics;
using System.Text;

using Pyxie.Runtime.Processes;

using Xunit;

namespace Pyxie.Tests.Runtime.Processes;

/// <summary><see cref="ProcessRunner"/> with input and output that are not text: git takes contents and prints them back byte for byte, and the result says when it does not hold all of it.</summary>
public sealed class ProcessRunnerExactOutputTests
{
	private const int EnoughBytes = 10_000_000;

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	// Every byte there is, every kind of line break, and bytes that are not UTF-8.
	private static byte[] AwkwardBytes()
	{
		return [.. Enumerable.Range(0, 256).Select(value => (byte)value), .. Encoding.Latin1.GetBytes("p\rone\0p\none\0p\r\none\0\r\r\n\n")];
	}

	// git's own shell, which is the one both Windows and Linux have.
	private static ProcessRequest Shell(string folder, string script)
	{
		return new ProcessRequest("git", ["-c", $"alias.run=!{script}", "run"], folder) { ExactOutputLimit = EnoughBytes };
	}

	// Stores the bytes in a repository and has git print them again.
	private static async Task<ProcessRequest> PrintingAsync(ProcessRunner runner, string folder, byte[] bytes)
	{
		Assert.True((await runner.RunAsync(new ProcessRequest("git", ["init", "--quiet"], folder), Token)).Succeeded, "git init failed.");
		ProcessResult stored = await runner.RunAsync(new ProcessRequest("git", ["hash-object", "-w", "--stdin"], folder) { ExactInput = bytes }, Token).WithinLimitAsync();
		Assert.True(stored.Succeeded, stored.Output);

		return new ProcessRequest("git", ["cat-file", "blob", stored.StandardOutput.Trim()], folder) { ExactOutputLimit = EnoughBytes };
	}

	[Fact]
	public async Task RunAsync_TakesInputAndGivesOutputByteForByte()
	{
		await using ScratchFolder scratch = new();
		using ProcessRunner runner = new(TimeProvider.System);

		ProcessResult result = await runner.RunAsync(await PrintingAsync(runner, scratch.Folder, AwkwardBytes()), Token).WithinLimitAsync();

		Assert.NotNull(result.ExactOutput);
		Assert.True(result.ExactOutput.IsWhole, "The process ended and printed less than the limit.");
		Assert.Equal(AwkwardBytes(), result.ExactOutput.Bytes.ToArray());
	}

	[Theory]
	[InlineData(3_000_000)]
	[InlineData(2_999_999)]
	[InlineData(0)]
	public async Task RunAsync_KeepsTheBeginningUpToTheLimitAndSaysWhenItWasCut(int limit)
	{
		await using ScratchFolder scratch = new();
		using ProcessRunner runner = new(TimeProvider.System);
		byte[] bytes = new byte[3_000_000];
		new Random(7).NextBytes(bytes);

		ProcessResult result = await runner.RunAsync(await PrintingAsync(runner, scratch.Folder, bytes) with { ExactOutputLimit = limit }, Token).WithinLimitAsync();

		Assert.True(result.Succeeded, "The process must not wait for room in its output.");
		Assert.NotNull(result.ExactOutput);
		Assert.Equal((limit < bytes.Length, false), (result.ExactOutput.IsCut, result.ExactOutput.IsUnfinished));
		Assert.True(result.ExactOutput.Bytes.Span.SequenceEqual(bytes.AsSpan(0, limit)), "The bytes kept are the first ones printed.");
	}

	[Fact]
	public async Task RunAsync_StillGivesTheTextOfBothStreamsToTheExcerptAndTheLog()
	{
		await using ScratchFolder scratch = new();
		string log = scratch.Combine("run.log");
		using ProcessRunner runner = new(TimeProvider.System);

		ProcessResult result = await runner.RunAsync(Shell(scratch.Folder, "printf 'one\\r\\ntwo\\rthree\\n\\nlast' && echo complaint >&2") with { LogPath = log }, Token).WithinLimitAsync();

		Assert.Equal("one\r\ntwo\rthree\n\nlast", Encoding.UTF8.GetString((result.ExactOutput ?? throw new InvalidOperationException("No exact output.")).Bytes.Span));
		string[] expected = ["one", "two", "three", "", "last"];
		Assert.Equal(expected, result.Output.Split('\n').Where(line => line != "complaint"));
		Assert.Contains("complaint", result.Output, StringComparison.Ordinal);
		Assert.Equal(expected, (await File.ReadAllLinesAsync(log, Token)).Where(line => line != "complaint"));
		Assert.Equal(string.Empty, result.StandardOutput);
	}

	[Fact]
	public async Task RunAsync_WithoutALimitForIt_GivesNoExactOutput()
	{
		await using ScratchFolder scratch = new();
		using ProcessRunner runner = new(TimeProvider.System);

		Assert.Null((await runner.RunAsync(FakeHarnessRequest.Create(scratch.Folder), Token).WithinLimitAsync()).ExactOutput);
	}

	[Fact]
	public async Task RunAsync_WhenAnotherProcessHoldsTheOutput_ReturnsWithoutWaitingForItAndSaysTheEndWasNotReached()
	{
		await using ScratchFolder scratch = new();
		using ProcessRunner runner = new(TimeProvider.System);
		Stopwatch stopwatch = Stopwatch.StartNew();

		ProcessResult result = await runner.RunAsync(Shell(scratch.Folder, "(cd / && exec sleep 20) & printf 'early'"), Token).WithinLimitAsync();

		Assert.Equal(0, result.ExitCode);
		Assert.NotNull(result.ExactOutput);
		Assert.Equal("early", Encoding.UTF8.GetString(result.ExactOutput.Bytes.Span));
		Assert.Equal((false, true, false), (result.ExactOutput.IsCut, result.ExactOutput.IsUnfinished, result.ExactOutput.IsWhole));
		Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(15), $"The run took {stopwatch.Elapsed}; it waited for the process that held the output.");
	}

	[Fact]
	public async Task RunAsync_WhenTheProcessIsKilledAtItsTimeout_GivesWhatItHadPrinted()
	{
		await using ScratchFolder scratch = new();
		using ProcessRunner runner = new(TimeProvider.System);

		ProcessResult result = await runner.RunAsync(Shell(scratch.Folder, "printf 'early'; cd / && exec sleep 120") with { Timeout = TimeSpan.FromSeconds(4) }, Token).WithinLimitAsync();

		Assert.Equal(ProcessOutcome.TimedOut, result.Outcome);
		Assert.NotNull(result.ExactOutput);
		Assert.Equal("early", Encoding.UTF8.GetString(result.ExactOutput.Bytes.Span));
	}

	[Fact]
	public async Task RunAsync_WhenCancelled_KillsTheProcess()
	{
		await using ScratchFolder scratch = new();
		using ProcessRunner runner = new(TimeProvider.System);
		using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
		Task<ProcessResult> run = runner.RunAsync(Shell(scratch.Folder, "echo started > started.txt; exec sleep 120"), stop.Token);
		await ChildProcessProbe.WaitForFileAsync(scratch.Combine("started.txt"), "the process to start");

		await stop.CancelAsync();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WithinLimitAsync());
	}

	[Fact]
	public async Task RunAsync_WithInputBothAsTextAndAsBytes_Throws()
	{
		await using ScratchFolder scratch = new();
		using ProcessRunner runner = new(TimeProvider.System);

		await Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync(FakeHarnessRequest.Create(scratch.Folder) with { StandardInput = "text", ExactInput = new byte[] { 1 } }, Token));
	}
}
