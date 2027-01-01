using Pyxie.Data.Instructions;
using Pyxie.Data.Transfer;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Transfer.Files;

/// <summary>Version 7 says which agent is the challenger and holds its briefing, and requires both wherever their section is in the file, so an export can never drop them unnoticed.</summary>
public sealed class SettingsFileVersion7Tests
{
	private const string Agent = """{"authentication":"account","name":"Claude","harness":"claudeCode","command":"claude","arguments":"-p","canWork":true,"canReview":true,"canMerge":false,"canChallenge":true}""";

	private static string FileWith(string member)
	{
		return $$"""{"format":"pyxie.project-settings","version":7,{{member}}}""";
	}

	[Fact]
	public void Read_GivesTheChallengerAndItsBriefing()
	{
		ProjectSettings read = ResultAssert.Succeeded(SettingsFileText.Read(FileWith($$"""
			"agents":[{{Agent}}],"instructions":{"worker":"Build it.","reviewer":"Check it.","challenger":"Break it.\r\n"}
			""")));

		Assert.True(Assert.Single(read.Agents ?? []).CanChallenge);
		Assert.Equal(new InstructionTemplates("Build it.", "Check it.", "Break it.\r\n"), read.Instructions);
		Assert.True(read.StatesChallenging, "What a version 7 file says about challenging is what an import does.");
	}

	[Theory]
	[InlineData("")]
	[InlineData(",\"canChallenge\":null")]
	public void Read_OfAnAgentThatDoesNotSayWhetherItChallenges_IsRefused(string member)
	{
		string file = FileWith($"\"agents\":[{Agent.Replace(",\"canChallenge\":true", member, StringComparison.Ordinal)}]");

		Assert.Equal("Agent 'Claude' has no \"canChallenge\".", ResultAssert.Failed(SettingsFileText.Read(file)));
	}

	[Fact]
	public void Read_OfInstructionsWithoutAnyBriefing_NamesAllThree()
	{
		Assert.Equal("The instructions section has no \"worker\".\nThe instructions section has no \"reviewer\".\nThe instructions section has no \"challenger\".", ResultAssert.Failed(SettingsFileText.Read(FileWith("\"instructions\":{}"))));
	}

	[Fact]
	public void Read_OfAMemberVersion7DoesNotName_IsRefused()
	{
		Assert.Contains("does not match file version 7 at instructions.proofCheck", ResultAssert.Failed(SettingsFileText.Read(FileWith("\"instructions\":{\"proofCheck\":\"Judge it.\"}"))), StringComparison.Ordinal);
	}
}
