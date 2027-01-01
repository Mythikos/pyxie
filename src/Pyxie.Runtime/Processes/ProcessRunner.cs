using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Pyxie.Runtime.Processes;

/// <summary>Runs commands to completion: git, gate commands, and agent harnesses. Output from both streams is captured as it arrives (and logged in full when asked), standard input is written and closed, and a process that times out or is cancelled is killed together with every process it started. On Windows every process also joins a job that ends with Pyxie, so nothing it started outlives it, even when Pyxie is killed.</summary>
public sealed class ProcessRunner : IDisposable
{
	// Once the process has exited (or been killed), the result waits at most this long for the rest of its output.
	private static readonly TimeSpan s_drainTimeout = TimeSpan.FromSeconds(2);

	private const int ReadBufferSize = 81_920;

	private readonly TimeProvider _timeProvider;
	private readonly ChildProcessJob _job = new();

	/// <summary>Initializes a new instance of the <see cref="ProcessRunner"/> class.</summary>
	/// <param name="timeProvider">The clock that measures how long processes run.</param>
	public ProcessRunner(TimeProvider timeProvider)
	{
		_timeProvider = timeProvider;
	}

	/// <summary>Ends every process this runner started that is still running.</summary>
	public void Dispose()
	{
		_job.Dispose();
	}

	/// <summary>Runs a command and waits for it to end.</summary>
	/// <param name="request">The command.</param>
	/// <param name="cancellationToken">A token that kills the process and its children when cancelled.</param>
	/// <returns>How the run ended and its output. Starting failures and timeouts are results, not exceptions.</returns>
	/// <exception cref="ArgumentException">The request gives standard input both as text and as bytes.</exception>
	/// <exception cref="OperationCanceledException">The token was cancelled; the process tree has been killed.</exception>
	public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
	{
		if (request.StandardInput is not null && request.ExactInput is not null)
		{
			throw new ArgumentException("Standard input is given either as text or as bytes.", nameof(request));
		}

		cancellationToken.ThrowIfCancellationRequested();

		if (CreateStartInfo(request, out string? problem) is not ProcessStartInfo startInfo)
		{
			return NotStarted(problem);
		}

		(StreamWriter? log, string? logProblem) = TryOpenLog(request.LogPath);
		OutputCapture capture = new(request.MaxOutputLength, log, logProblem);
		OutputCapture standardOutput = new(request.MaxStandardOutputLength ?? request.MaxOutputLength, log: null, logProblem: null);
		ExactOutputCapture? exactOutput = request.ExactOutputLimit is int limit ? new ExactOutputCapture(limit) : null;
		using Process process = new() { StartInfo = startInfo, EnableRaisingEvents = true };
		using CancellationTokenSource abandoned = new();
		Task exactReading = Task.CompletedTask;
		Stream? exactStream = null;
		TaskCompletionSource exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
		process.Exited += (_, _) => exited.TrySetResult();
		process.OutputDataReceived += (_, line) =>
		{
			AddLine(capture, line);
			AddLine(standardOutput, line);
		};
		process.ErrorDataReceived += (_, line) => AddLine(capture, line);

		long started = _timeProvider.GetTimestamp();
		try
		{
			try
			{
				process.Start();
			}
			catch (Win32Exception exception)
			{
				return NotStarted($"The command {request.Command} could not start: {exception.Message}");
			}

			_job.Add(process);
			process.BeginErrorReadLine();
			if (exactOutput is null)
			{
				process.BeginOutputReadLine();
			}
			else
			{
				exactStream = process.StandardOutput.BaseStream;
				exactReading = ReadExactAsync(exactStream, exactOutput, capture, abandoned.Token);
			}

			using CancellationTokenSource timeout = new(request.Timeout, _timeProvider);
			using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

			try
			{
				try
				{
					await WriteInputAsync(process, request, linked.Token);
				}
				catch (IOException)
				{
					// The process closed its input before reading all of it; its exit code says how it went.
				}

				// The process itself, not its output: a daemon it leaves behind (a build server, a watcher) can hold the output pipes open long after it exited.
				await exited.Task.WaitAsync(linked.Token);
			}
			catch (OperationCanceledException) when (linked.IsCancellationRequested)
			{
				await KillAsync(process, exactReading);
				cancellationToken.ThrowIfCancellationRequested();

				return new ProcessResult(ProcessOutcome.TimedOut, -1, capture.ToString(), _timeProvider.GetElapsedTime(started), null) { StandardOutput = standardOutput.ToString(), IsStandardOutputCut = standardOutput.IsCut, ExactOutput = exactOutput?.Seal() };
			}

			TimeSpan duration = _timeProvider.GetElapsedTime(started);
			await DrainAsync(process, exactReading);

			return new ProcessResult(ProcessOutcome.Exited, process.ExitCode, capture.ToString(), duration, null) { StandardOutput = standardOutput.ToString(), IsStandardOutputCut = standardOutput.IsCut, ExactOutput = exactOutput?.Seal() };
		}
		finally
		{
			capture.Seal();
			standardOutput.Seal();
			exactOutput?.Seal();

			// The process closes the stream only when it reads it itself. A read that is still waiting, because another process holds the pipe, ends by itself once that process does.
			await abandoned.CancelAsync();
			exactStream?.Dispose();
			await CloseLogAsync(log);
		}
	}

	/// <summary>Starts a process that answers requests on its standard input and output until the caller disposes it. Nothing of the request's input, output limits, or log applies.</summary>
	/// <param name="request">The command. Its <see cref="ProcessRequest.Timeout"/> is for the whole life of the process.</param>
	/// <param name="problem">Why the process could not start; otherwise <see langword="null"/>.</param>
	/// <returns>The process, or <see langword="null"/> when it could not start.</returns>
	internal ProcessSession? TryStart(ProcessRequest request, [NotNullWhen(false)] out string? problem)
	{
		if (CreateStartInfo(request, out problem) is not ProcessStartInfo startInfo)
		{
			return null;
		}

		OutputCapture errors = new(request.MaxOutputLength, log: null, logProblem: null);
		Process process = new() { StartInfo = startInfo };
		process.ErrorDataReceived += (_, line) => AddLine(errors, line);
		try
		{
			process.Start();
		}
		catch (Win32Exception exception)
		{
			process.Dispose();
			problem = $"The command {request.Command} could not start: {exception.Message}";

			return null;
		}

		_job.Add(process);
		process.BeginErrorReadLine();

		return new ProcessSession(process, errors, new CancellationTokenSource(request.Timeout, _timeProvider));
	}

	private static ProcessStartInfo? CreateStartInfo(ProcessRequest request, out string? problem)
	{
		if (!Directory.Exists(request.WorkingDirectory))
		{
			problem = $"The working directory {request.WorkingDirectory} does not exist.";

			return null;
		}

		string? executable = CommandLine.Resolve(request.Command, request.WorkingDirectory);
		if (executable is null)
		{
			problem = $"The command {request.Command} was not found.";

			return null;
		}

		ProcessStartInfo startInfo = new()
		{
			WorkingDirectory = request.WorkingDirectory,
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardInput = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			StandardOutputEncoding = Encoding.UTF8,
			StandardErrorEncoding = Encoding.UTF8,
			StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
		};

		if (CommandLine.IsBatchFile(executable))
		{
			problem = CommandLine.TryBuildBatchCommandLine(executable, request.Arguments, out string commandLine);
			if (problem is not null)
			{
				return null;
			}

			startInfo.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
			startInfo.Arguments = commandLine;
		}
		else
		{
			startInfo.FileName = executable;
			foreach (string argument in request.Arguments)
			{
				startInfo.ArgumentList.Add(argument);
			}
		}

		foreach ((string name, string value) in request.Environment)
		{
			startInfo.Environment[name] = value;
		}

		problem = null;

		return startInfo;
	}

	private static ProcessResult NotStarted(string? error)
	{
		return new ProcessResult(ProcessOutcome.NotStarted, -1, string.Empty, TimeSpan.Zero, error);
	}

	// The log is best effort: a run whose log cannot be opened still runs, keeping its output in the result, and the excerpt says why there is no log.
	private static (StreamWriter? Log, string? Problem) TryOpenLog(string? path)
	{
		if (path is null || Path.GetDirectoryName(path) is not string folder)
		{
			return (null, null);
		}

		try
		{
			Directory.CreateDirectory(folder);

			return (new StreamWriter(path, append: true, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true }, null);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return (null, $"The round log could not be opened: {exception.Message}");
		}
	}

	private static async Task CloseLogAsync(StreamWriter? log)
	{
		if (log is null)
		{
			return;
		}

		try
		{
			await log.DisposeAsync();
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// The last lines may be missing from the log; the result keeps them.
		}
	}

	private static void AddLine(OutputCapture capture, DataReceivedEventArgs line)
	{
		// The final event of each stream carries null to mark its end.
		if (line.Data is not null)
		{
			capture.Add(line.Data);
		}
	}

	// Reads standard output to its end, also past what is kept, so the process never waits for room in the pipe. The text of it goes to the excerpt and the log as it does for a caller that takes lines. The task never fails: output whose end was not reached says so itself.
	private static async Task ReadExactAsync(Stream stream, ExactOutputCapture exact, OutputCapture capture, CancellationToken cancellationToken)
	{
		OutputLines lines = new(capture.Add);
		byte[] buffer = new byte[ReadBufferSize];
		try
		{
			int read;
			while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
			{
				exact.Add(buffer.AsSpan(0, read));
				lines.Add(buffer.AsSpan(0, read));
			}

			lines.End();
			exact.End();
		}
		catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException)
		{
		}
	}

	private static async Task WriteInputAsync(Process process, ProcessRequest request, CancellationToken cancellationToken)
	{
		StreamWriter stdin = process.StandardInput;
		if (request.ExactInput is ReadOnlyMemory<byte> bytes)
		{
			await stdin.BaseStream.WriteAsync(bytes, cancellationToken);
			await stdin.BaseStream.FlushAsync(cancellationToken);
		}
		else if (request.StandardInput is string input)
		{
			await stdin.WriteAsync(input.AsMemory(), cancellationToken);
			await stdin.FlushAsync(cancellationToken);
		}

		stdin.Close();
	}

	private static async Task KillAsync(Process process, Task exactReading)
	{
		try
		{
			process.Kill(entireProcessTree: true);
		}
		catch (InvalidOperationException)
		{
			// It exited on its own between the timeout and the kill.
		}

		await DrainAsync(process, exactReading);
	}

	// Gives the output that is still in the pipes a bounded time to arrive. A process left running by the one that exited (or that escaped a kill) can hold the pipes open; the excerpt keeps what arrived by then.
	private static async Task DrainAsync(Process process, Task exactReading)
	{
		using CancellationTokenSource drain = new(s_drainTimeout);
		try
		{
			await process.WaitForExitAsync(drain.Token);
			await exactReading.WaitAsync(drain.Token);
		}
		catch (OperationCanceledException) when (drain.IsCancellationRequested)
		{
		}
	}
}
