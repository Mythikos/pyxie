using System.Security.Cryptography;
using System.Text;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Services.Pipeline;

/// <summary>Digests captured from the original builder before replacing it with templates, with only line endings canonicalized for cross-platform builds.</summary>
public sealed class DefaultInstructionParityTests
{
	[Theory]
	[InlineData(RoundKind.Work, 0, "5C32B9EE41F014B47349D193831FA7133F2CFE36E9850BB3E1C4AC6D7576C97B")]
	[InlineData(RoundKind.Review, 2, "FB998687C2A5CF332AC1E7617C900FBFA3F6154177417F557D7FC53B67AA1E02")]
	[InlineData(RoundKind.Work, 3, "E42C28D4E15E0543675F53078DC2569F339670405F4CEB190379CAE1FA1747E2")]
	[InlineData(RoundKind.Work, 7, "C7783CE8B89B1EEF8EB5581883B7345F3C91A8F83D273588201158203FE70906")]
	[InlineData(RoundKind.Resolve, 7, "A561F24EEA284DB8C8FD5B35F2D5C4FA7B31CB2777EF1160CA2F8AA7BD28F35D")]
	[InlineData(RoundKind.Review, 9, "39A4DE76B70AE1B2735F2590922CFF3AA8AC54F54C96821696B558C9DF4290F2")]
	public void DefaultsMatchTheOriginalAgentFile(RoundKind kind, int count, string expected)
	{
		WorkCard card = InMemoryCard.Create(name: "Login", description: "Handle plus addresses.");
		(RoundKind Kind, RoundOutcome Outcome)[] run = [(RoundKind.Work, RoundOutcome.Completed), (RoundKind.Gate, RoundOutcome.Passed), (RoundKind.Review, RoundOutcome.Rejected), (RoundKind.Work, RoundOutcome.Completed), (RoundKind.Gate, RoundOutcome.Passed), (RoundKind.Review, RoundOutcome.Approved), (RoundKind.Merge, RoundOutcome.Conflicted), (RoundKind.Resolve, RoundOutcome.Resolved), (RoundKind.Gate, RoundOutcome.Passed)];
		CardRound[] history = [.. run.Take(count).Select((round, index) => TestRound.Create(index + 1, round.Kind, round.Outcome, note: $"note-{index + 1}", report: $"report-{index + 1}"))];

		string rendered = CardBriefingBuilder.Build(card, kind, count + 1, history, "main").ReplaceLineEndings("\n");
		Assert.Equal(expected, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rendered))));
	}
}
