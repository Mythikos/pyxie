using Pyxie.Data.Entities;
using Pyxie.Data.Enums;

namespace Pyxie.Data.Instructions;

/// <summary>Deterministic sample rounds used by the settings editor's preview.</summary>
internal static class InstructionExample
{
	internal static Dictionary<string, string> Values(RoundKind kind, int scenario)
	{
		WorkCard card = new()
		{
			Id = 7,
			Name = "Fix the login",
			Description = "Allow people to sign in with a plus sign in their email address.",
			Category = new Category { Name = "Bug" },
			Attempt = scenario == 0 ? 1 : 2,
		};

		List<CardRound> rounds = [];
		int attempt = 1;
		if (kind == RoundKind.Review || scenario > 0)
		{
			Add(RoundKind.Work, RoundOutcome.Completed, "Updated email parsing.", "Verified sign-in with a plus address.");
			Add(RoundKind.Gate, RoundOutcome.Passed, "Tests passed.", "48 tests passed.");
		}

		if (scenario == 1)
		{
			Add(RoundKind.Review, RoundOutcome.Rejected, "Cover existing accounts.", "Add a regression test for existing accounts.");
			attempt = 2;
			if (kind == RoundKind.Review)
			{
				Add(RoundKind.Work, RoundOutcome.Completed, "Added the regression test.", "Verified new and existing accounts.");
				Add(RoundKind.Gate, RoundOutcome.Passed, "Tests passed.", "49 tests passed.");
			}
			else
			{
				Add(RoundKind.Work, RoundOutcome.Interrupted, "Stopped while adding the regression test.", "The existing-account fixture is ready.");
			}
		}
		else if (scenario == 2)
		{
			Add(RoundKind.Review, RoundOutcome.Approved, "Ready to merge.", null);
			Add(RoundKind.Merge, RoundOutcome.Conflicted, "Login.cs conflicted.", "The target branch also changed email normalization.");
			attempt = 2;
			if (kind == RoundKind.Review)
			{
				Add(RoundKind.Resolve, RoundOutcome.Resolved, "Kept both changes.", "Preserved normalization and plus-address support in Login.cs.");
				Add(RoundKind.Gate, RoundOutcome.Passed, "Tests passed.", "50 tests passed.");
			}
		}

		return InstructionContext.Create(card, kind, rounds.Count + 1, rounds, "main");

		void Add(RoundKind stage, RoundOutcome outcome, string note, string? report)
		{
			rounds.Add(new CardRound { Sequence = rounds.Count + 1, Attempt = attempt, Kind = stage, Outcome = outcome, Note = note, Report = report });
		}
	}
}
