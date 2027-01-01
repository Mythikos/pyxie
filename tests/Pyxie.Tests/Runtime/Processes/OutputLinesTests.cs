using System.Text;

using Pyxie.Runtime.Processes;

using Xunit;

namespace Pyxie.Tests.Runtime.Processes;

/// <summary>Output read as bytes is shown as the same lines of text as output the framework reads, wherever the reads happened to split it.</summary>
public sealed class OutputLinesTests
{
	[Theory]
	[InlineData(1)]
	[InlineData(3)]
	[InlineData(1000)]
	public void Add_SplitsAtEveryKindOfLineBreakWhereverAReadEnds(int readLength)
	{
		List<string> lines = [];
		OutputLines output = new(lines.Add);

		foreach (byte[] read in Encoding.UTF8.GetBytes("one\r\ntwo\rthr\u00E9\u20ACe\n\n\r\r\nlast").Chunk(readLength))
		{
			output.Add(read);
		}

		output.End();

		Assert.Equal(["one", "two", "thr\u00E9\u20ACe", "", "", "", "last"], lines);
	}

	[Fact]
	public void Add_ForALineWithoutEnd_PassesItOnInPieces()
	{
		List<string> lines = [];
		OutputLines output = new(lines.Add);

		output.Add(new byte[2_500_000]);
		output.End();

		Assert.Equal([1_000_000, 1_000_000, 500_000], lines.Select(line => line.Length));
	}
}
