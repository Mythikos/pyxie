using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Instructions;
using Pyxie.Data.Limits;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Services.Pipeline;

public sealed class InstructionRendererTests
{
	[Fact]
	public void LiteralDraftOwnsTheEntireBriefing()
	{
		const string template = "  Only these instructions — no generated footer. \r\n";
		Assert.Null(InstructionRenderer.Validate(template, RoundKind.Work));
		Assert.Equal(template, InstructionRenderer.Preview(template, RoundKind.Work, 1));
	}

	[Theory]
	[InlineData("")]
	[InlineData("\r\n\t")]
	[InlineData("{MISSING}")]
	[InlineData("{GATE_RESULTS}")]
	[InlineData("{#SETBACK}{/HISTORY}")]
	[InlineData("{#SETBACK}missing end")]
	[InlineData("{/SETBACK}")]
	[InlineData("{#SETBACK")]
	[InlineData("{#SETBACK}{UNKNOWN}{/SETBACK}")]
	public void ValidationRejectsInvalidOrWrongRoleTokensIncludingHiddenSections(string template)
	{
		Assert.NotNull(InstructionRenderer.Validate(template, RoundKind.Work));
	}

	[Fact]
	public void LiteralBracesJsonShellVariablesAndInsertedValuesSurviveWithoutReevaluation()
	{
		const string template = """{{CARD_ID}} {{#MISSING}} {{/MISSING}} ${HOME} {"example":1} {CARD_NAME}""";
		WorkCard card = InMemoryCard.Create(name: "{#HISTORY}{UNKNOWN} {{CARD_ID}}");
		InstructionTemplates settings = InstructionTemplates.Default with { Worker = template };
		Assert.Null(InstructionRenderer.Validate(template, RoundKind.Work));
		Assert.Equal("""{CARD_ID} {#MISSING} {/MISSING} ${HOME} {"example":1} {#HISTORY}{UNKNOWN} {{CARD_ID}}""", CardBriefingBuilder.Build(card, RoundKind.Work, 1, [], "main", settings));
	}

	[Fact]
	public void MarkdownAnchorsPathsShellExpressionsAndQuotedIncompleteExamplesRemainUsable()
	{
		const string template = """## Build {#build} {/path} {{#EXAMPLE ${{CARD_ID}}""";
		Assert.Null(InstructionRenderer.Validate(template, RoundKind.Work));
		Assert.Equal("""## Build {#build} {/path} {#EXAMPLE ${{CARD_ID}}""", InstructionRenderer.Preview(template, RoundKind.Work, 0));
	}

	[Fact]
	public void OptionalSectionsCanBeNestedAndAppearOnlyInTheirRound()
	{
		const string template = "A{#SETBACK}B{#MERGE_CONFLICT}C{/MERGE_CONFLICT}D{/SETBACK}E";
		Assert.Equal("AE", InstructionRenderer.Preview(template, RoundKind.Work, 0));
		Assert.Equal("ABDE", InstructionRenderer.Preview(template, RoundKind.Work, 1));
		Assert.Equal("ABCDE", InstructionRenderer.Preview(template, RoundKind.Work, 2));
	}

	[Fact]
	public void SetbackPreviewIncludesTheFirstRejectionAndTheWorkersInterruptedSecondAttempt()
	{
		const string template = "{SETBACK}\n{UNFINISHED_ATTEMPT}\nCurrent attempt {ATTEMPT}";
		string preview = InstructionRenderer.Preview(template, RoundKind.Work, 1);
		Assert.Contains("Round 3, attempt 1, Review, Rejected.", preview, StringComparison.Ordinal);
		Assert.Contains("Round 4, attempt 2, Work, Interrupted.", preview, StringComparison.Ordinal);
		Assert.Contains("The existing-account fixture is ready.", preview, StringComparison.Ordinal);
		Assert.EndsWith("Current attempt 2", preview, StringComparison.Ordinal);
	}

	[Theory]
	[InlineData("\n")]
	[InlineData("\r")]
	[InlineData("\r\n")]
	public void ConditionsOnSeparateLinesPreserveTheAuthoredLineBreaksBetweenVisibleContent(string newline)
	{
		string template = string.Join(newline, "Always", "{#SETBACK}", "On retry", "{/SETBACK}", "Footer");
		Assert.Equal("Always" + newline + "Footer", InstructionRenderer.Preview(template, RoundKind.Work, 0));
		Assert.Equal(string.Join(newline, "Always", "On retry", "Footer"), InstructionRenderer.Preview(template, RoundKind.Work, 1));
	}

	[Theory]
	[InlineData(0, "Always")]
	[InlineData(1, "Conditional\nAlways")]
	public void DirectiveAtTheStartAddsNoEmptyLine(int scenario, string expected)
	{
		const string template = "{#SETBACK}\nConditional\n{/SETBACK}\nAlways";
		Assert.Equal(expected, InstructionRenderer.Preview(template, RoundKind.Work, scenario));
	}

	[Theory]
	[InlineData(0, "")]
	[InlineData(1, "Outer")]
	[InlineData(2, "Inner\r\nOuter")]
	public void NestedStandaloneBlocksAtBothBoundariesRemoveOnlyTheirOwnLines(int scenario, string expected)
	{
		const string template = "{#SETBACK}\r\n  {#MERGE_CONFLICT}  \r\nInner\r\n  {/MERGE_CONFLICT}\r\nOuter\r\n{/SETBACK}";
		Assert.Equal(expected, InstructionRenderer.Preview(template, RoundKind.Work, scenario));
	}

	[Fact]
	public void AVisibleLeadingBlankLineAndATrailingNewlineSurviveConditionalRemoval()
	{
		const string template = "{#SETBACK}\n\n{CARD_ID}\n{/SETBACK}\n";
		Assert.Equal("\n7\n", InstructionRenderer.Preview(template, RoundKind.Work, 1));
		Assert.Empty(InstructionRenderer.Preview(template, RoundKind.Work, 0));
	}

	[Fact]
	public void OversizedRepeatedEvidenceCannotOverwriteTrailingCriteriaOrExpandInsertedTokens()
	{
		const string header = "Criteria before the evidence:\n";
		const string footer = "\n\nReview language access and keyboard navigation.\n";
		string template = header + string.Concat(Enumerable.Repeat("{GATE_RESULTS}", 75)) + footer;
		string report = "{CARD_NAME} begin " + new string('x', PyxieLimits.MaxRoundReportLength - 40) + " end {CARD_ID}";
		CardRound[] rounds = [TestRound.Create(1, RoundKind.Gate, RoundOutcome.Passed, report: report)];
		InstructionTemplates settings = InstructionTemplates.Default with { Reviewer = template };

		string output = CardBriefingBuilder.Build(InMemoryCard.Create(), RoundKind.Review, 2, rounds, "main", settings);
		Assert.InRange(output.Length, 1, PyxieLimits.MaxBriefingLength);
		Assert.StartsWith(header, output, StringComparison.Ordinal);
		Assert.EndsWith(footer, output, StringComparison.Ordinal);
		Assert.Contains("{CARD_NAME} begin", output, StringComparison.Ordinal);
		Assert.Contains("end {CARD_ID}", output, StringComparison.Ordinal);
	}

	[Fact]
	public void ProjectTemplatesDoNotSteerTheDedicatedMergeAgent()
	{
		InstructionTemplates custom = new("custom worker", "custom reviewer", InstructionTemplates.Default.Challenger);
		string output = CardBriefingBuilder.Build(InMemoryCard.Create(), RoundKind.Resolve, 1, [], "main", custom);
		Assert.Contains("The merge must come back as one merge commit", output, StringComparison.Ordinal);
		Assert.DoesNotContain("custom", output, StringComparison.Ordinal);
	}

	[Fact]
	public void TruncationRetainsWholeUnicodeCharactersAtEveryCut()
	{
		string data = "x" + string.Concat(Enumerable.Repeat("🦊", 9_000));
		string[] clipped = [ReportText.Clip(data, 3), ReportText.Truncate(data, 100), ReportText.Excerpt(data, 15_000, 5_000)];
		foreach (string value in clipped)
		{
			Assert.Equal(value, System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(value)));
		}
	}
}
