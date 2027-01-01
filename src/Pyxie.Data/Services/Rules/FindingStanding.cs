namespace Pyxie.Data.Services.Rules;

/// <summary>What became of a finding the challenger proved (see <see cref="PipelineRules.FindingStandingOf"/>).</summary>
public enum FindingStanding
{
	/// <summary>The proof check is running, or ended without a ruling, and the card was not worked on since. The finding sent nothing back.</summary>
	AwaitingRuling = 0,

	/// <summary>The reviewer upheld the finding. The ruling sent the card back to its worker.</summary>
	Upheld = 1,

	/// <summary>The reviewer dismissed the finding, so it sent nothing back.</summary>
	Dismissed = 2,

	/// <summary>Nobody ruled on the finding and it sent the card back to its worker itself: the card had no reviewer, or its proof check ended without a ruling and the card was worked on again.</summary>
	SentToWorker = 3,
}
