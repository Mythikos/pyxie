namespace Pyxie.Data.Services.ReadModels;

/// <summary>Who has the project's challenger role, seen from the agent a person means to take it from.</summary>
public enum ChallengerHolder
{
	/// <summary>The agent itself is the challenger.</summary>
	ThisAgent,

	/// <summary>Another agent is the challenger, so nothing may be taken from it on this agent's account.</summary>
	AnotherAgent,

	/// <summary>The project has no challenger.</summary>
	Nobody,
}
