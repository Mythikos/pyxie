using System.Text;

using Pyxie.Runtime.Git;

using Xunit;

namespace Pyxie.Tests.Runtime.Git;

/// <summary>A path is the bytes git has: two paths that would be the same text are two paths, and each reads as what it is, on one line.</summary>
public sealed class GitPathTests
{
	// One character for each byte.
	private static GitPath Path(string bytes)
	{
		return new GitPath(Encoding.Latin1.GetBytes(bytes));
	}

	[Theory]
	[InlineData("p\rone", "p\none")]
	[InlineData("p\r\none", "p\none")]
	[InlineData("p\u00FE", "p\u00FF")]
	[InlineData("p\u00FF", "p\u00EF\u00BF\u00BD")]
	[InlineData("p\rone", "\"p\\rone\"")]
	[InlineData("p\rone", "p\\rone")]
	[InlineData("Name", "name")]
	public void TwoPathsWithDifferentBytes_AreDifferentAndReadDifferently(string first, string second)
	{
		Assert.NotEqual(Path(first), Path(second));
		Assert.True(Path(first) != Path(second), "The operator must agree with Equals.");
		Assert.NotEqual(Path(first).ToString(), Path(second).ToString());
		Assert.Equal(2, new HashSet<GitPath> { Path(first), Path(second), Path(first) }.Count);
	}

	[Theory]
	[InlineData("docs/plain name.txt", "docs/plain name.txt")]
	[InlineData("docs/caf\u00C3\u00A9.txt", "docs/caf\u00E9.txt")]
	[InlineData("p\rone", "\"p\\rone\"")]
	[InlineData("a\nb\tc\u0007\u0008\u000B\u000C", "\"a\\nb\\tc\\a\\b\\v\\f\"")]
	[InlineData("not\u00FFutf8", "\"not\\377utf8\"")]
	[InlineData("escape\u001Bdelete\u007F", "\"escape\\033delete\\177\"")]
	[InlineData("say \"hi\"\\", "\"say \\\"hi\\\"\\\\\"")]
	[InlineData("line\u00E2\u0080\u00A8separator", "\"line\\342\\200\\250separator\"")]
	[InlineData("next\u00C2\u0085line", "\"next\\302\\205line\"")]
	[InlineData("half a letter\u00C3", "\"half a letter\\303\"")]
	public void ToString_WritesWhatIsNotPrintableTheWayGitDoes(string bytes, string expected)
	{
		Assert.Equal(expected, Path(bytes).ToString());
	}

	[Fact]
	public void CompareTo_OrdersByTheBytes()
	{
		GitPath[] paths = [Path("b"), Path("a\u00FF"), Path("a"), Path("a\n"), Path("B")];

		Assert.Equal([Path("B"), Path("a"), Path("a\n"), Path("a\u00FF"), Path("b")], paths.Order());
	}

	[Fact]
	public void Split_GivesTheNamesOnTheWay()
	{
		Assert.Equal([Path("a\rb"), Path("c\u00FF"), Path("d")], Path("a\rb/c\u00FF/d").Split());
		Assert.Equal([Path("alone")], Path("alone").Split());
	}

	[Fact]
	public void Append_PutsANameBelowAFolderAndBelowTheRoot()
	{
		Assert.Equal(Path("a\rb/c\u00FF"), Path("a\rb").Append(Path("c\u00FF")));
		Assert.Equal(Path("name"), default(GitPath).Append(Path("name")));
	}

	[Fact]
	public void FromTextAndText_KeepLineBreaksAsTheyAre()
	{
		Assert.Equal(Path("a\r\nb\rc\u00C3\u00A9"), GitPath.FromText("a\r\nb\rc\u00E9"));
		Assert.Equal("a\r\nb\rc\u00E9", Path("a\r\nb\rc\u00C3\u00A9").Text);
	}

	[Fact]
	public void ThePathsMemory_IsACopyOfTheOutputItCameFrom()
	{
		byte[] output = [(byte)'a', (byte)'b'];
		GitPath path = new(output);
		output[0] = (byte)'x';

		Assert.Equal(Path("ab"), path);
	}
}
