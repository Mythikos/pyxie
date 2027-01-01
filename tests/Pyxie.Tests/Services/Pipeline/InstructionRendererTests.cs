using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Instructions;
using Pyxie.Data.Limits;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Data.Services.Rules;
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
		Assert.Equal(template, InstructionRenderer.Preview(template, RoundKind.Work, 1, CardChallenge.ChallengersChoice));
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
		Assert.Equal("""## Build {#build} {/path} {#EXAMPLE ${{CARD_ID}}""", InstructionRenderer.Preview(template, RoundKind.Work, 0, CardChallenge.ChallengersChoice));
	}

	[Fact]
	public void OptionalSectionsCanBeNestedAndAppearOnlyInTheirRound()
	{
		const string template = "A{#SETBACK}B{#MERGE_CONFLICT}C{/MERGE_CONFLICT}D{/SETBACK}E";
		Assert.Equal("AE", InstructionRenderer.Preview(template, RoundKind.Work, 0, CardChallenge.ChallengersChoice));
		Assert.Equal("ABDE", InstructionRenderer.Preview(template, RoundKind.Work, 1, CardChallenge.ChallengersChoice));
		Assert.Equal("ABCDE", InstructionRenderer.Preview(template, RoundKind.Work, 2, CardChallenge.ChallengersChoice));
	}

	[Fact]
	public void SetbackPreviewIncludesTheFirstRejectionAndTheWorkersInterruptedSecondAttempt()
	{
		const string template = "{SETBACK}\n{UNFINISHED_ATTEMPT}\nCurrent attempt {ATTEMPT}";
		string preview = InstructionRenderer.Preview(template, RoundKind.Work, 1, CardChallenge.ChallengersChoice);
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
		Assert.Equal("Always" + newline + "Footer", InstructionRenderer.Preview(template, RoundKind.Work, 0, CardChallenge.ChallengersChoice));
		Assert.Equal(string.Join(newline, "Always", "On retry", "Footer"), InstructionRenderer.Preview(template, RoundKind.Work, 1, CardChallenge.ChallengersChoice));
	}

	[Theory]
	[InlineData(0, "Always")]
	[InlineData(1, "Conditional\nAlways")]
	public void DirectiveAtTheStartAddsNoEmptyLine(int scenario, string expected)
	{
		const string template = "{#SETBACK}\nConditional\n{/SETBACK}\nAlways";
		Assert.Equal(expected, InstructionRenderer.Preview(template, RoundKind.Work, scenario, CardChallenge.ChallengersChoice));
	}

	[Theory]
	[InlineData(0, "")]
	[InlineData(1, "Outer")]
	[InlineData(2, "Inner\r\nOuter")]
	public void NestedStandaloneBlocksAtBothBoundariesRemoveOnlyTheirOwnLines(int scenario, string expected)
	{
		const string template = "{#SETBACK}\r\n  {#MERGE_CONFLICT}  \r\nInner\r\n  {/MERGE_CONFLICT}\r\nOuter\r\n{/SETBACK}";
		Assert.Equal(expected, InstructionRenderer.Preview(template, RoundKind.Work, scenario, CardChallenge.ChallengersChoice));
	}

	[Fact]
	public void AVisibleLeadingBlankLineAndATrailingNewlineSurviveConditionalRemoval()
	{
		const string template = "{#SETBACK}\n\n{CARD_ID}\n{/SETBACK}\n";
		Assert.Equal("\n7\n", InstructionRenderer.Preview(template, RoundKind.Work, 1, CardChallenge.ChallengersChoice));
		Assert.Empty(InstructionRenderer.Preview(template, RoundKind.Work, 0, CardChallenge.ChallengersChoice));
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

	[Theory]
	[InlineData(0, CardChallenge.ChallengersChoice, "May decline.")]
	[InlineData(1, CardChallenge.ChallengersChoice, "May decline.")]
	[InlineData(2, CardChallenge.ChallengersChoice, "May decline.")]
	[InlineData(0, CardChallenge.Always, "Must challenge.")]
	[InlineData(1, CardChallenge.Always, "Must challenge.")]
	[InlineData(2, CardChallenge.Always, "Must challenge.")]
	public void ChallengerPreviewShowsOnlyTheSectionOfTheChosenSettingInEveryScenario(int scenario, CardChallenge challenge, string expected)
	{
		const string template = "{#CAN_DECLINE}May decline.{/CAN_DECLINE}{#MUST_CHALLENGE}Must challenge.{/MUST_CHALLENGE}";

		Assert.Equal(expected, InstructionRenderer.Preview(template, RoundKind.Challenge, scenario, challenge));
	}

	[Theory]
	[InlineData(0, CardChallenge.ChallengersChoice)]
	[InlineData(1, CardChallenge.ChallengersChoice)]
	[InlineData(2, CardChallenge.ChallengersChoice)]
	[InlineData(0, CardChallenge.Always)]
	[InlineData(1, CardChallenge.Always)]
	[InlineData(2, CardChallenge.Always)]
	public void ChallengerPreviewEqualsTheBriefingThePipelineBuildsForSuchACard(int scenario, CardChallenge challenge)
	{
		string template = InstructionTemplates.Default.Challenger;
		List<CardRound> rounds = InstructionExample.Rounds(RoundKind.Challenge, scenario);
		WorkCard card = InstructionExample.Card(scenario, challenge);
		Assert.Equal(challenge, card.Challenge);

		string preview = InstructionRenderer.Preview(template, RoundKind.Challenge, scenario, challenge);

		Assert.Equal(CardBriefingBuilder.Build(card, RoundKind.Challenge, rounds.Count + 1, rounds, "main"), preview);
		Assert.Equal(challenge == CardChallenge.Always, preview.Contains("This card is always challenged", StringComparison.Ordinal));
		Assert.Equal(challenge == CardChallenge.ChallengersChoice, preview.Contains("- `declined`:", StringComparison.Ordinal));
	}

	// Every sample round must be what the pipeline opens after the one before it, and the last must lead to the challenge being previewed.
	[Theory]
	[InlineData(0, CardChallenge.ChallengersChoice)]
	[InlineData(1, CardChallenge.ChallengersChoice)]
	[InlineData(2, CardChallenge.ChallengersChoice)]
	[InlineData(0, CardChallenge.Always)]
	[InlineData(1, CardChallenge.Always)]
	[InlineData(2, CardChallenge.Always)]
	public void ChallengerPreviewShowsAHistoryThePipelineCanProduce(int scenario, CardChallenge challenge)
	{
		WorkCard card = InstructionExample.Card(scenario, challenge);
		List<CardRound> rounds = InstructionExample.Rounds(RoundKind.Challenge, scenario);
		Assert.Equal((RoundKind.Work, 1), (rounds[0].Kind, rounds[0].Attempt));
		for (int count = 1; count <= rounds.Count; count++)
		{
			CardRound finished = rounds[count - 1];
			List<CardRound> history = rounds[..count];
			CardProgress progress = new(finished.Attempt, card.AttemptLimit, HasGates: true, HasReviewer: true, HasMerger: true, PipelineRules.IsApprovedSinceLastWork(history), challenge, HasChallenger: true, PipelineRules.ChallengeStandingOf(history, challenge));

			PipelineStep next = PipelineRules.Next(finished.Kind, Assert.NotNull(finished.Outcome), progress);

			Assert.Equal(count < rounds.Count ? (rounds[count].Kind, rounds[count].Attempt) : (RoundKind.Challenge, card.Attempt), (Assert.NotNull(next.Round), next.Attempt));
		}

		Assert.Equal(ChallengeStanding.Open, PipelineRules.ChallengeStandingOf(rounds, challenge));
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(2)]
	public void ChallengerPreviewRefusesACardThatIsNeverChallenged(int scenario)
	{
		Assert.Throws<ArgumentOutOfRangeException>(() => InstructionRenderer.Preview("Break it", RoundKind.Challenge, scenario, CardChallenge.Never));
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	public void OnlyTheRolesAProjectWritesInstructionsForHaveAPreview(int scenario)
	{
		Assert.Throws<ArgumentOutOfRangeException>(() => InstructionRenderer.Preview("Resolve it", RoundKind.Resolve, scenario, CardChallenge.Always));
	}

	[Theory]
	[InlineData(RoundKind.Work)]
	[InlineData(RoundKind.Review)]
	public void WorkerAndReviewerPreviewsDoNotDependOnTheChallengeSetting(RoundKind kind)
	{
		string template = kind == RoundKind.Work ? InstructionTemplates.Default.Worker : InstructionTemplates.Default.Reviewer;
		for (int scenario = 0; scenario <= 2; scenario++)
		{
			string[] previews = [.. Enum.GetValues<CardChallenge>().Select(challenge => InstructionRenderer.Preview(template, kind, scenario, challenge))];

			Assert.Single(previews.Distinct());
		}
	}
}
