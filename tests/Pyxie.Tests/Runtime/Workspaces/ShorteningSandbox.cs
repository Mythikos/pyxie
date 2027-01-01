using Pyxie.Runtime.Processes;
using Pyxie.Runtime.Sandboxes;

namespace Pyxie.Tests.Runtime.Workspaces;

/// <summary>A sandbox that runs everything in another one but keeps only a few characters of what each command prints, the way a command that prints more than Pyxie keeps comes back. Disposing it leaves the inner sandbox to its owner.</summary>
public sealed class ShorteningSandbox : ISandbox
{
	private readonly ISandbox _inner;
	private readonly int _maxOutputLength;

	/// <summary>Initializes a new instance of the <see cref="ShorteningSandbox"/> class.</summary>
	/// <param name="inner">The sandbox commands run in.</param>
	/// <param name="maxOutputLength">The most characters of output a command's result keeps.</param>
	public ShorteningSandbox(ISandbox inner, int maxOutputLength)
	{
		_inner = inner;
		_maxOutputLength = maxOutputLength;
	}

	/// <inheritdoc/>
	public string Name => _inner.Name;

	/// <inheritdoc/>
	public string InputFolder => _inner.InputFolder;

	/// <inheritdoc/>
	public string OutputFolder => _inner.OutputFolder;

	/// <inheritdoc/>
	public string InputPath => _inner.InputPath;

	/// <inheritdoc/>
	public string OutputPath => _inner.OutputPath;

	/// <inheritdoc/>
	public string WorkPath => _inner.WorkPath;

	/// <inheritdoc/>
	public bool IsSpoiled => _inner.IsSpoiled;

	/// <inheritdoc/>
	public Task<ProcessResult> RunAsync(SandboxCommand command, CancellationToken cancellationToken)
	{
		return _inner.RunAsync(command with { MaxOutputLength = _maxOutputLength }, cancellationToken);
	}

	/// <inheritdoc/>
	public Task WriteFileAsync(string path, string content, CancellationToken cancellationToken)
	{
		return _inner.WriteFileAsync(path, content, cancellationToken);
	}

	/// <inheritdoc/>
	public Task<string?> ReadFileAsync(string path, int maxLength, CancellationToken cancellationToken)
	{
		return _inner.ReadFileAsync(path, maxLength, cancellationToken);
	}

	/// <inheritdoc/>
	public Task EndProcessesAsync(CancellationToken cancellationToken)
	{
		return _inner.EndProcessesAsync(cancellationToken);
	}

	/// <inheritdoc/>
	public Task DeleteFileAsync(string path, CancellationToken cancellationToken)
	{
		return _inner.DeleteFileAsync(path, cancellationToken);
	}

	/// <inheritdoc/>
	public ValueTask DisposeAsync()
	{
		return ValueTask.CompletedTask;
	}
}
