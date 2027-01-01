using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Media;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Media;

public sealed class MediaStoreInputsTests
{
	private const long MiB = 1024 * 1024;

	private static WorkCard CardWithMediaFromEveryStage()
	{
		WorkCard card = InMemoryCard.Create();
		RoundKind[] kinds = [RoundKind.Work, RoundKind.Review, RoundKind.Challenge, RoundKind.ProofCheck];
		card.MediaFiles.Add(new MediaFile { Id = Guid.NewGuid(), Name = "Person" });
		foreach ((int index, RoundKind kind) in kinds.Index())
		{
			card.Rounds.Add(TestRound.Create(index + 1, kind, RoundOutcome.Errored));
			card.MediaFiles.Add(new MediaFile { Id = Guid.NewGuid(), RoundId = index + 1, Name = kind.ToString() });
		}

		return card;
	}

	[Theory]
	[InlineData(RoundKind.Challenge, "Challenge,Person,Work")]
	[InlineData(RoundKind.ProofCheck, "Challenge,Person,ProofCheck,Review,Work")]
	[InlineData(RoundKind.Work, "Challenge,Person,ProofCheck,Review,Work")]
	[InlineData(RoundKind.Review, "Challenge,Person,ProofCheck,Review,Work")]
	public void InputsFor_KeepsWhatAReviewerProducedFromTheChallengerOnly(RoundKind kind, string expected)
	{
		Assert.Equal(expected, string.Join(",", MediaStore.InputsFor(CardWithMediaFromEveryStage(), kind).Files.Select(file => file.Name).Order(StringComparer.Ordinal)));
	}

	[Theory]
	[InlineData(RoundKind.ProofCheck)]
	[InlineData(RoundKind.Work)]
	[InlineData(RoundKind.Review)]
	[InlineData(RoundKind.Challenge)]
	public void InputsFor_KeepsTheProofFilesOfEveryChallengeButOnlyTheLatestWork(RoundKind kind)
	{
		WorkCard card = InMemoryCard.Create();
		(RoundKind Kind, RoundOutcome Outcome, string File)[] history =
		[
			(RoundKind.Work, RoundOutcome.Completed, "first-work"),
			(RoundKind.Challenge, RoundOutcome.Challenged, "earlier-proof"),
			(RoundKind.Work, RoundOutcome.Completed, "work"),
			(RoundKind.Challenge, RoundOutcome.Interrupted, "repro"),
			(RoundKind.Challenge, RoundOutcome.Challenged, "log"),
		];
		foreach ((int index, (RoundKind producer, RoundOutcome outcome, string file)) in history.Index())
		{
			card.Rounds.Add(TestRound.Create(index + 1, producer, outcome));
			card.MediaFiles.Add(new MediaFile { Id = Guid.NewGuid(), RoundId = index + 1, Name = file });
		}

		Assert.Equal(["earlier-proof", "log", "repro", "work"], MediaStore.InputsFor(card, kind).Files.Select(file => file.Name).Order(StringComparer.Ordinal));
	}

	[Fact]
	public void InputsFor_AfterTenRoundsOf500MiB_SuppliesTheNewestWithinOneGiBAndCountsTheRest()
	{
		WorkCard card = InMemoryCard.Create();
		for (int sequence = 1; sequence <= 10; sequence++)
		{
			Produce(card, sequence, RoundKind.Challenge, RoundOutcome.Errored, 500 * MiB, $"evidence-{sequence:00}");
		}

		RoundMediaSelection media = MediaStore.InputsFor(card, RoundKind.Work);

		Assert.Equal(["evidence-09", "evidence-10"], Supplied(media));
		Assert.Equal((8, 8 * 500 * MiB), (media.OmittedFiles, media.OmittedBytes));
	}

	[Fact]
	public void InputsFor_WhenAFileDoesNotFit_StillTakesSmallerOlderOnes()
	{
		WorkCard card = InMemoryCard.Create();
		Produce(card, 1, RoundKind.Challenge, RoundOutcome.Errored, 24 * MiB, "small");
		Produce(card, 2, RoundKind.Challenge, RoundOutcome.Errored, 100 * MiB, "large");
		Produce(card, 3, RoundKind.Challenge, RoundOutcome.Errored, 1000 * MiB, "newest");

		RoundMediaSelection media = MediaStore.InputsFor(card, RoundKind.Work);

		Assert.Equal(["newest", "small"], Supplied(media));
		Assert.Equal((1, 100 * MiB), (media.OmittedFiles, media.OmittedBytes));
	}

	[Theory]
	[InlineData(RoundKind.Work)]
	[InlineData(RoundKind.Review)]
	[InlineData(RoundKind.ProofCheck)]
	public void InputsFor_TheLatestProvenFinding_KeepsAllItsFilesWhateverANewerProofCheckAttached(RoundKind kind)
	{
		WorkCard card = InMemoryCard.Create();
		Produce(card, 1, RoundKind.Challenge, RoundOutcome.Challenged, 1, "older-proof");
		Produce(card, 2, RoundKind.Challenge, RoundOutcome.Challenged, 1, "proof-a", "proof-b", "proof-c");
		Produce(card, 3, RoundKind.ProofCheck, RoundOutcome.Upheld, 1, [.. Enumerable.Range(1, MediaLimits.MaxFiles).Select(number => $"ruling-{number:00}")]);

		RoundMediaSelection media = MediaStore.InputsFor(card, kind);

		string[] supplied = Supplied(media);
		Assert.Equal(MediaLimits.MaxFiles, supplied.Length);
		Assert.Equal(["proof-a", "proof-b", "proof-c"], supplied.Where(name => name.StartsWith("proof", StringComparison.Ordinal)));
		Assert.Equal(["ruling-01", "ruling-47"], supplied.Where(name => name is "ruling-01" or "ruling-47" or "ruling-48" or "older-proof"));
		Assert.Equal((4, 4L), (media.OmittedFiles, media.OmittedBytes));
	}

	[Fact]
	public void InputsFor_TheLatestProvenFinding_ComesBeforeNewerFilesForTheBytesToo()
	{
		WorkCard card = InMemoryCard.Create();
		Produce(card, 1, RoundKind.Challenge, RoundOutcome.Challenged, 200 * MiB, "proof");
		Produce(card, 2, RoundKind.ProofCheck, RoundOutcome.Upheld, 1000 * MiB, "ruling");

		RoundMediaSelection media = MediaStore.InputsFor(card, RoundKind.Work);

		Assert.Equal(["proof"], Supplied(media));
		Assert.Equal((1, 1000 * MiB), (media.OmittedFiles, media.OmittedBytes));
	}

	[Fact]
	public void InputsFor_ContextAndTheLatestWork_TakeNothingFromTheLimitOfTheEvidence()
	{
		WorkCard card = InMemoryCard.Create();
		card.MediaFiles.Add(new MediaFile { Id = Guid.NewGuid(), Name = "context", Length = MediaLimits.MaxBatchBytes });
		Produce(card, 1, RoundKind.Work, RoundOutcome.Completed, MediaLimits.MaxBatchBytes, "work");
		Produce(card, 2, RoundKind.Challenge, RoundOutcome.Challenged, MediaLimits.MaxBatchBytes, "proof");

		RoundMediaSelection media = MediaStore.InputsFor(card, RoundKind.ProofCheck);

		Assert.Equal(["context", "proof", "work"], Supplied(media));
		Assert.Equal((0, 0L), (media.OmittedFiles, media.OmittedBytes));
	}

	[Fact]
	public void InputsFor_AChallenge_IsNotToldOfAReviewersFilesAndGivesThemNoneOfTheLimit()
	{
		WorkCard card = InMemoryCard.Create();
		Produce(card, 1, RoundKind.Challenge, RoundOutcome.Errored, 600 * MiB, "oldest");
		Produce(card, 2, RoundKind.Challenge, RoundOutcome.Challenged, 600 * MiB, "proof");
		Produce(card, 3, RoundKind.ProofCheck, RoundOutcome.Errored, 1000 * MiB, "ruling");
		Produce(card, 4, RoundKind.Review, RoundOutcome.Approved, 1, "review");

		RoundMediaSelection media = MediaStore.InputsFor(card, RoundKind.Challenge);

		Assert.Equal(["proof"], Supplied(media));
		Assert.Equal((1, 600 * MiB), (media.OmittedFiles, media.OmittedBytes));
	}

	private static void Produce(WorkCard card, int sequence, RoundKind kind, RoundOutcome outcome, long length, params string[] names)
	{
		card.Rounds.Add(TestRound.Create(sequence, kind, outcome));
		foreach ((int index, string name) in names.Index())
		{
			card.MediaFiles.Add(new MediaFile { Id = Guid.NewGuid(), RoundId = sequence, Name = name, Length = length, CreatedUtc = DateTime.UnixEpoch.AddHours(sequence).AddSeconds(index) });
		}
	}

	private static string[] Supplied(RoundMediaSelection media)
	{
		return [.. media.Files.Select(file => file.Name).Order(StringComparer.Ordinal)];
	}
}
