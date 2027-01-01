using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Media;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Media;

public sealed class MediaStoreInputsTests
{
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
		Assert.Equal(expected, string.Join(",", MediaStore.InputsFor(CardWithMediaFromEveryStage(), kind).Select(file => file.Name).Order(StringComparer.Ordinal)));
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

		Assert.Equal(["earlier-proof", "log", "repro", "work"], MediaStore.InputsFor(card, kind).Select(file => file.Name).Order(StringComparer.Ordinal));
	}
}
