using System.ComponentModel;
using System.Diagnostics;

namespace Pyxie.Runtime.Processes;

/// <summary>A process that answers requests for as long as its caller has some, for work that would otherwise start a process for each (see <see cref="ProcessRunner.TryStart"/>). Its streams are the process's own, byte for byte. Reading never waits for ever: when the time the process has is over it is killed, and its output ends. Not safe for use by two callers at once.</summary>
internal sealed class ProcessSession : IAsyncDisposable
{
	// Once its input is closed, the process gets this long to end by itself.
	private static readonly TimeSpan s_endTimeout = TimeSpan.FromSeconds(2);

	private readonly Process _process;
	private readonly OutputCapture _errors;
	private readonly CancellationTokenSource _lifetime;
	private readonly CancellationTokenRegistration _killing;

	/// <summary>Initializes a new instance of the <see cref="ProcessSession"/> class.</summary>
	/// <param name="process">The process, started with all its streams redirected and its standard error being read into <paramref name="errors"/>.</param>
	/// <param name="errors">What the process prints on standard error.</param>
	/// <param name="lifetime">Cancelled when the time the process has is over. The session disposes it.</param>
	public ProcessSession(Process process, OutputCapture errors, CancellationTokenSource lifetime)
	{
		_process = process;
		_errors = errors;
		_lifetime = lifetime;
		_killing = lifetime.Token.Register(Kill);
	}

	/// <summary>Gets the process's standard input.</summary>
	public Stream Input => _process.StandardInput.BaseStream;

	/// <summary>Gets the process's standard output.</summary>
	public Stream Output => _process.StandardOutput.BaseStream;

	/// <summary>Gets what the process has printed on standard error.</summary>
	public string Errors => _errors.ToString();

	/// <summary>Gets a value indicating whether the process was killed because its time was over.</summary>
	public bool IsTimedOut => _lifetime.IsCancellationRequested;

	/// <summary>Kills the process with its children, which ends its output, so a read that is waiting returns.</summary>
	public void Kill()
	{
		try
		{
			_process.Kill(entireProcessTree: true);
		}
		catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException)
		{
			// It, or a child of it, ended by itself.
		}
	}

	/// <summary>Ends the process: its input is closed, and it is killed when that does not end it.</summary>
	/// <returns>A task that completes when the process is gone.</returns>
	public async ValueTask DisposeAsync()
	{
		try
		{
			_process.StandardInput.Close();
		}
		catch (IOException)
		{
			// It ended before it read all it was sent.
		}

		using CancellationTokenSource end = new(s_endTimeout);
		try
		{
			await _process.WaitForExitAsync(end.Token);
		}
		catch (OperationCanceledException) when (end.IsCancellationRequested)
		{
			Kill();
		}

		await _killing.DisposeAsync();
		_lifetime.Dispose();
		_errors.Seal();
		_process.Dispose();
	}
}
