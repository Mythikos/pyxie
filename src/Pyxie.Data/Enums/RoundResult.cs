namespace Pyxie.Data.Enums;

/// <summary>What the pipeline reports when a round finishes. <see cref="Services.Rules.PipelineRules.OutcomeOf"/> turns it into the round's <see cref="RoundOutcome"/>, and <see cref="Services.Rules.PipelineRules.Next"/> decides what follows.</summary>
public enum RoundResult
{
	/// <summary>The work was done, the gates passed, the reviewer approved, the merge landed, the merge agent resolved the conflicts, the challenger found nothing, or the proof of its finding proves nothing.</summary>
	Succeeded = 0,

	/// <summary>A gate failed, the reviewer rejected the work, the merge conflicted, the challenger proved a finding, or the reviewer found that proof valid. Not valid for a work or resolve round.</summary>
	Failed = 1,

	/// <summary>The target branch had moved on and was merged into the card's branch, so the gates must check the combination. Valid for merge rounds only.</summary>
	Outdated = 2,

	/// <summary>Something broke that another attempt may get past, for example a harness crash, a timeout, or a missing result file. Uses an attempt.</summary>
	Errored = 3,

	/// <summary>The round cannot run until a person fixes something, for example a command that does not start or an agent that needs the task clarified. Stops the card at once.</summary>
	Blocked = 4,

	/// <summary>The challenger chose not to challenge the work. Valid for challenge rounds only, on a card that leaves the challenger the choice.</summary>
	Declined = 5,

	/// <summary>The challenger reported a finding without proof. Valid for challenge rounds only.</summary>
	Unproven = 6,
}
