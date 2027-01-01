using Pyxie.Data.Enums;
using Pyxie.Data.Instructions;

namespace Pyxie.Data.Services.Inputs;

/// <summary>The editor's and importer's shared rules for the text sent to each role.</summary>
public static class InstructionSettingsInputRules
{
	/// <summary>Checks every role without modifying the authored text.</summary>
	/// <param name="templates">The briefings from the editor or settings file.</param>
	/// <returns>The problems that prevent saving.</returns>
	public static IReadOnlyList<string> Check(InstructionTemplates? templates)
	{
		if (templates is null)
		{
			return ["Supply the worker, reviewer, and challenger instructions."];
		}

		List<string> problems = [];
		CheckRole("Worker", RoundKind.Work, templates.Worker, problems);
		CheckRole("Reviewer", RoundKind.Review, templates.Reviewer, problems);
		CheckRole("Challenger", RoundKind.Challenge, templates.Challenger, problems);
		return problems;
	}

	private static void CheckRole(string role, RoundKind kind, string? briefing, List<string> problems)
	{
		if (InstructionRenderer.Validate(briefing, kind) is string error)
		{
			problems.Add($"{role} briefing: {error}");
		}
	}
}
