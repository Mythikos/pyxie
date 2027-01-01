namespace Pyxie.Runtime.Processes;

/// <summary>A process's standard output byte for byte, for a program that parses it (see <see cref="ProcessRequest.ExactOutputLimit"/>). Reading output as lines of text changes it: every kind of line break becomes the same one, and bytes that are not text become a replacement character.</summary>
/// <param name="Bytes">What the process printed, or the beginning of it when <paramref name="IsCut"/> or <paramref name="IsUnfinished"/>.</param>
/// <param name="IsCut">Whether the process printed more than the limit.</param>
/// <param name="IsUnfinished">Whether the end of the output was not reached: a process that the command left running still held the output when the time to wait for it was over, or the command was killed.</param>
public sealed record ExactOutput(ReadOnlyMemory<byte> Bytes, bool IsCut, bool IsUnfinished)
{
	/// <summary>Gets a value indicating whether <see cref="Bytes"/> is everything the process printed. A program that parses anything less would take a part of the answer for the whole.</summary>
	public bool IsWhole => !IsCut && !IsUnfinished;
}
