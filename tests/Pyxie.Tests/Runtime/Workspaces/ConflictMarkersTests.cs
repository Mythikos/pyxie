using Pyxie.Runtime.Workspaces;

using Xunit;

namespace Pyxie.Tests.Runtime.Workspaces;

/// <summary>The lines git writes around the sides of a conflict are told from other lines by their form. Whether one of them was left behind is for <see cref="ConflictMarkerSearchTests"/>.</summary>
public sealed class ConflictMarkersTests
{
	[Theory]
	[InlineData("<<<<<<< HEAD", 7)]
	[InlineData("<<<<<<<", 7)]
	[InlineData(">>>>>>> feature/branch", 7)]
	[InlineData("||||||| merged common ancestors", 7)]
	[InlineData("=======", 7)]
	[InlineData("<<<<<<<< HEAD:one.txt", 8)]
	[InlineData("||||||||| merged common ancestors", 9)]
	[InlineData("========", 8)]
	[InlineData("< a", 1)]
	[InlineData("", 0)]
	[InlineData("<<<<<<<HEAD", 0)]
	[InlineData(">>>>>>>>>text", 0)]
	[InlineData("======= trailing text", 0)]
	[InlineData(" =======", 0)]
	[InlineData("<<<<<<<=", 0)]
	[InlineData("<>=<>=<", 0)]
	[InlineData("text <<<<<<< HEAD", 0)]
	public void LengthOf_ForALine_CountsTheSignsOfAMarkerOnly(string line, int expected)
	{
		Assert.Equal(expected, ConflictMarkers.LengthOf(line));
	}

	// conflict-marker-size can be anything from 1.
	[Theory]
	[InlineData("a\n<<<<< HEAD\nours\n=====\ntheirs\n>>>>> main\nb", "1-5")]
	[InlineData("< HEAD\nours\n=\ntheirs\n> main", "0-4")]
	[InlineData("<<<<< HEAD\n||||| base\nold\n=====\n>>>>> main\n<<<<< HEAD\n=====\n>>>>> main", "0-4 5-7")]
	[InlineData("<<< HEAD\n<<<<< HEAD:a\n=====\n>>>>> main:b\n===\n>>> main", "1-3 0-5")]
	[InlineData("<<< HEAD\n>>> f(1)\n===\n>>> f(2)\n>>> main", "0-3 0-4")]
	[InlineData("<<<<< HEAD\nours\n===\ntheirs\n>>>>> main", "")]
	[InlineData("<<<<< HEAD\nours\n>>>>> main\n=====", "")]
	[InlineData("=====\n>>>>> main", "")]
	[InlineData("<\n=\n>", "")]
	[InlineData("<<\n==\n>>", "")]
	[InlineData("> a quote\n=\n> another", "")]
	public void FindConflicts_ForLines_FindsOnlyWholeConflicts(string text, string expected)
	{
		Assert.Equal(expected, string.Join(' ', ConflictMarkers.FindConflicts(text.Split('\n')).Select(conflict => $"{conflict.Open}-{conflict.Close}")));
	}
}
