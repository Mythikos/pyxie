using System.Globalization;
using System.Text;

namespace Pyxie.Runtime.Git;

/// <summary>Writes bytes git printed as one line of text, with C escapes for what is not printable or not UTF-8, so that a name in them can neither add a line to a report nor pass for another name.</summary>
internal static class GitText
{
	/// <summary>Determines whether a name reads as itself: UTF-8 with no control character, line break, double quote, or backslash.</summary>
	/// <param name="bytes">The name.</param>
	/// <returns><see langword="true"/> when the name needs no quotes.</returns>
	public static bool IsPlain(ReadOnlySpan<byte> bytes)
	{
		while (!bytes.IsEmpty)
		{
			if (Rune.DecodeFromUtf8(bytes, out Rune rune, out int length) != System.Buffers.OperationStatus.Done || NeedsEscape(rune, quoted: true))
			{
				return false;
			}

			bytes = bytes[length..];
		}

		return true;
	}

	/// <summary>Writes bytes as one line of text.</summary>
	/// <param name="bytes">The bytes.</param>
	/// <param name="quoted">Whether the text goes between double quotes, so a double quote and a backslash are escaped too.</param>
	/// <returns>The text, with everything that is not printable as a C escape.</returns>
	public static string Escape(ReadOnlySpan<byte> bytes, bool quoted)
	{
		StringBuilder text = new();
		while (!bytes.IsEmpty)
		{
			bool valid = Rune.DecodeFromUtf8(bytes, out Rune rune, out int length) == System.Buffers.OperationStatus.Done;
			if (valid && !NeedsEscape(rune, quoted))
			{
				text.Append(rune.ToString());
			}
			else
			{
				foreach (byte value in bytes[..length])
				{
					text.Append(Escape(value));
				}
			}

			bytes = bytes[length..];
		}

		return text.ToString();
	}

	private static bool NeedsEscape(Rune rune, bool quoted)
	{
		return Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator || (quoted && rune.Value is '"' or '\\');
	}

	private static string Escape(byte value)
	{
		return value switch
		{
			(byte)'\a' => @"\a",
			(byte)'\b' => @"\b",
			(byte)'\t' => @"\t",
			(byte)'\n' => @"\n",
			(byte)'\v' => @"\v",
			(byte)'\f' => @"\f",
			(byte)'\r' => @"\r",
			(byte)'"' => "\\\"",
			(byte)'\\' => @"\\",
			_ => $"\\{(value >> 6) & 7}{(value >> 3) & 7}{value & 7}",
		};
	}
}
