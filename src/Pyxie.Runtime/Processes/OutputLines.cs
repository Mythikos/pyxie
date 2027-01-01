using System.Text;

namespace Pyxie.Runtime.Processes;

/// <summary>Turns output that is read as bytes into the lines of text people read, the way the framework does for output it reads itself: UTF-8, with a carriage return, a line feed, or both ending a line. A line too long to hold is passed on in pieces.</summary>
internal sealed class OutputLines
{
	private const int MaxLineLength = 1_000_000;

	private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
	private readonly StringBuilder _line = new();
	private readonly Action<string> _add;
	private bool _afterCarriageReturn;

	/// <summary>Initializes a new instance of the <see cref="OutputLines"/> class.</summary>
	/// <param name="add">Takes each line, without its line break.</param>
	public OutputLines(Action<string> add)
	{
		_add = add;
	}

	/// <summary>Adds what was read next, and passes on the lines it completes.</summary>
	/// <param name="bytes">The bytes.</param>
	public void Add(ReadOnlySpan<byte> bytes)
	{
		Add(bytes, flush: false);
	}

	/// <summary>Passes on what is left of a last line without a line break.</summary>
	public void End()
	{
		Add([], flush: true);
		if (_line.Length > 0)
		{
			Pass();
		}
	}

	private void Add(ReadOnlySpan<byte> bytes, bool flush)
	{
		char[] text = new char[_decoder.GetCharCount(bytes, flush)];
		_decoder.GetChars(bytes, text, flush);
		foreach (char character in text)
		{
			bool endsCarriageReturn = _afterCarriageReturn && character == '\n';
			_afterCarriageReturn = character == '\r';
			if (endsCarriageReturn)
			{
				continue;
			}

			if (character is '\r' or '\n')
			{
				Pass();
				continue;
			}

			_line.Append(character);
			if (_line.Length == MaxLineLength)
			{
				Pass();
			}
		}
	}

	private void Pass()
	{
		_add(_line.ToString());
		_line.Clear();
	}
}
