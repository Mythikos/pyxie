using Pyxie.Web.Components.Settings.Models;

using Xunit;

namespace Pyxie.Tests.Web;

public sealed class InstructionEditorTextTests
{
	[Theory]
	[InlineData("One\r\nTwo\nThree", "One\nMiddle\nTwo\nThree", "One\r\nMiddle\nTwo\nThree")]
	[InlineData("One\rTwo", "One\nTwo\nThree", "One\rTwo\rThree")]
	[InlineData("One\r\nTwo\nThree\rFour", "One\nchanged\nmore changes\nFour", "One\r\nchanged\nmore changes\rFour")]
	[InlineData("One\u2028Two\rThree", "One\u2028Two\nFour", "One\u2028Two\rFour")]
	public void ApplyingTheBrowsersEditRetainsUntouchedSeparatorsAndUsesALocalEndingForNewLines(string original, string browser, string expected)
	{
		Assert.Equal(expected, InstructionEditorText.ApplyEdit(original, original, browser));
	}
}
