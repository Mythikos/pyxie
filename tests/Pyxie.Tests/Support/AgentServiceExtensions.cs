using Pyxie.Data.Entities;
using Pyxie.Data.Services;
using Pyxie.Data.Services.Inputs;

using Xunit;

namespace Pyxie.Tests.Support;

/// <summary>Changes of agents a test makes on the side, knowing what the project has now.</summary>
internal static class AgentServiceExtensions
{
	/// <summary>Gives the challenger role to an agent, or to nobody, taking it from whoever has it now.</summary>
	/// <param name="service">The agent service.</param>
	/// <param name="agentId">The agent, or <see langword="null"/> to clear the role.</param>
	/// <returns>A task that completes when the change succeeded.</returns>
	public static async Task ReplaceChallengerAsync(this IAgentService service, int? agentId)
	{
		Agent? current = (await service.ListAsync(TestContext.Current.CancellationToken)).SingleOrDefault(agent => agent.CanChallenge);
		ResultAssert.Succeeded(await service.SetChallengerAsync(agentId, current?.Id, ChallengerRemovalConsent.Unconditional, TestContext.Current.CancellationToken));
	}
}
