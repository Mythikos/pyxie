namespace Pyxie.Runtime.Processes;

/// <summary>Collects a process's standard output byte for byte, up to a limit. What is past the limit is dropped, so the process never waits for room in its pipe. Safe to read while the output is still arriving.</summary>
internal sealed class ExactOutputCapture
{
	private readonly Lock _gate = new();
	private readonly MemoryStream _bytes = new();
	private readonly int _limit;
	private bool _cut;
	private bool _ended;
	private bool _sealed;

	/// <summary>Initializes a new instance of the <see cref="ExactOutputCapture"/> class.</summary>
	/// <param name="limit">The most bytes to keep.</param>
	public ExactOutputCapture(int limit)
	{
		_limit = limit;
	}

	/// <summary>Adds what was read next.</summary>
	/// <param name="bytes">The bytes.</param>
	public void Add(ReadOnlySpan<byte> bytes)
	{
		lock (_gate)
		{
			if (_sealed)
			{
				return;
			}

			int kept = Math.Min(bytes.Length, _limit - (int)_bytes.Length);
			_bytes.Write(bytes[..kept]);
			_cut |= kept < bytes.Length;
		}
	}

	/// <summary>Notes that the output was read to its end.</summary>
	public void End()
	{
		lock (_gate)
		{
			_ended |= !_sealed;
		}
	}

	/// <summary>Stops taking output and gets what was read.</summary>
	/// <returns>The output.</returns>
	public ExactOutput Seal()
	{
		lock (_gate)
		{
			_sealed = true;

			return new ExactOutput(_bytes.ToArray(), _cut, !_ended);
		}
	}
}
