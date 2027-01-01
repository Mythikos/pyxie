using Pyxie.Data.Instructions;
using Pyxie.Data.Transfer;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Transfer.Files;

public sealed class InstructionSettingsFileTests
{
	private const string Version4Fixture = """
		{
		  "format": "pyxie.project-settings",
		  "version": 4,
		  "instructions": {
		    "worker": "",
		    "reviewer": "Check the return paths.\r\n",
		    "workerLaunch": "Complete the work.",
		    "reviewerLaunch": " Read .pyxie/briefing.md. "
		  }
		}
		""";

	[Fact]
	public void Version4_KeepsBriefingsAndDiscardsLegacyLaunchText()
	{
		ProjectSettings read = ResultAssert.Succeeded(SettingsFileText.Read(Version4Fixture));
		Assert.Equal([TransferSection.Instructions], read.Sections);
		Assert.Equal(new InstructionTemplates("", "Check the return paths.\r\n", InstructionTemplates.Default.Challenger), read.Instructions);
	}

	[Theory]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(3)]
	public void OlderFileFormatsStillRefuseTheNewMember(int version)
	{
		string older = Version4Fixture.Replace("\"version\": 4", $"\"version\": {version}", StringComparison.Ordinal);
		Assert.Contains("at instructions", ResultAssert.Failed(SettingsFileText.Read(older)), StringComparison.Ordinal);
	}

	[Fact]
	public void Version4_StillRequiresItsOriginalFields()
	{
		string malformed = """{"format":"pyxie.project-settings","version":4,"instructions":{"worker":"","reviewer":null}}""";
		string problems = ResultAssert.Failed(SettingsFileText.Read(malformed));
		Assert.Equal("The instructions section has no \"reviewer\".\nThe instructions section has no \"workerLaunch\".\nThe instructions section has no \"reviewerLaunch\".", problems);
	}

	[Theory]
	[InlineData("workerLaunch")]
	[InlineData("reviewerLaunch")]
	public void Version5_RefusesTheRetiredFields(string legacyField)
	{
		string malformed = $$$"""{"format":"pyxie.project-settings","version":5,"instructions":{"worker":"Implement it.","reviewer":"Review it.","{{{legacyField}}}":"ignored?"}}""";
		Assert.Contains("instructions." + legacyField, ResultAssert.Failed(SettingsFileText.Read(malformed)), StringComparison.Ordinal);
	}

	[Fact]
	public void Version5_RequiresBothBriefingStrings()
	{
		string malformed = """{"format":"pyxie.project-settings","version":5,"instructions":{"worker":null}}""";
		Assert.Equal("The instructions section has no \"worker\".\nThe instructions section has no \"reviewer\".", ResultAssert.Failed(SettingsFileText.Read(malformed)));
	}
}
