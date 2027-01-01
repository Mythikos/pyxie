namespace Pyxie.Data.Services.Rules;

/// <summary>Where the challenge of a card's latest work stands (see <see cref="PipelineRules.ChallengeStandingOf"/>).</summary>
public enum ChallengeStanding
{
	/// <summary>The latest work was not challenged yet.</summary>
	Open = 0,

	/// <summary>The challenger proved a finding and nobody has judged the proof yet.</summary>
	AwaitingProofCheck = 1,

	/// <summary>The challenge is over and the work may merge.</summary>
	Settled = 2,
}
