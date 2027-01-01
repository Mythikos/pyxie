using System.Globalization;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Runtime.Orchestration;
using Pyxie.Runtime.Processes;
using Pyxie.Runtime.Sandboxes;

namespace Pyxie.Runtime.Harnesses;

/// <summary>Runs an agent's round in the card's sandbox. Writes the captured briefing into the repository, sends the round's snapshot of Pyxie's fixed prompt on standard input, and reads the result file. The agent's arguments are split and expanded separately (<see cref="AgentArgumentTokens"/>).</summary>
public sealed class HarnessRunner
{
	// The agent's own report carries what matters; this much of its console output is kept for when it breaks.
	private const int MaxCapturedOutput = 60_000;

	/// <summary>Runs the agent of a round in a sandbox.</summary>
	/// <param name="work">The round, with the agent and briefing it recorded.</param>
	/// <param name="sandbox">The card's sandbox.</param>
	/// <param name="repository">The card's repository, as the sandbox sees it.</param>
	/// <param name="logPath">Where the agent's full console output is kept.</param>
	/// <param name="timeout">How long the agent may run.</param>
	/// <param name="cancellationToken">A token that stops the agent when cancelled.</param>
	/// <returns>The verdict: what the agent reported, or why the round broke.</returns>
	/// <exception cref="OperationCanceledException">The token was cancelled; the agent has been stopped.</exception>
	public async Task<RoundVerdict> RunAsync(PipelineWork work, ISandbox sandbox, string repository, string logPath, TimeSpan timeout, CancellationToken cancellationToken)
	{
		if (work.Agent is not AgentSnapshot agent || !work.Kind.RunsAgent())
		{
			return RoundVerdict.Blocked("No agent was recorded for this round.");
		}

		if (string.IsNullOrWhiteSpace(agent.Command))
		{
			return RoundVerdict.Blocked($"Agent '{agent.Name}' has no command to run.");
		}

		if (AgentArgumentTokens.TryExpand(CommandLine.Split(agent.Arguments), work, out IReadOnlyList<string> expanded) is string tokenProblem)
		{
			return RoundVerdict.Blocked($"Agent '{agent.Name}' cannot start. {tokenProblem}");
		}

		string resultPath = SandboxPaths.Combine(repository, PipelineContract.ResultFile);
		await sandbox.WriteFileAsync(SandboxPaths.Combine(repository, PipelineContract.BriefingFile), work.Briefing ?? string.Empty, cancellationToken);
		await sandbox.DeleteFileAsync(resultPath, cancellationToken);

		SandboxCommand command = new(agent.Command, expanded, repository)
		{
			StandardInput = work.LaunchMessage,
			Timeout = timeout,
			LogPath = logPath,
			MaxOutputLength = MaxCapturedOutput,
		};

		ProcessResult result = await sandbox.RunAsync(command, cancellationToken);

		switch (result.Outcome)
		{
			case ProcessOutcome.NotStarted:
				return RoundVerdict.Blocked($"Agent '{agent.Name}' could not start: {result.StartError}");

			case ProcessOutcome.TimedOut:
				return RoundVerdict.Errored($"Agent '{agent.Name}' was stopped after running for {Duration.Describe(timeout)}.", result.Output);

			case ProcessOutcome.Exited when result.ExitCode != 0:
				return RoundVerdict.Errored(string.Create(CultureInfo.InvariantCulture, $"Agent '{agent.Name}' exited with code {result.ExitCode}."), result.Output);
		}

		string? text = await sandbox.ReadFileAsync(resultPath, HarnessResultFile.MaxLength + 1, cancellationToken);
		(RoundVerdict? verdict, string? problem) = HarnessResultFile.Read(text, work.Kind);

		if (verdict is null)
		{
			return RoundVerdict.Errored(problem ?? $"The agent did not write {PipelineContract.ResultFile}.", result.Output);
		}

		return verdict.Result == RoundResult.Declined && !work.MayDecline ? CannotDecline(verdict) : verdict;
	}

	// A challenger that declines a card that is always challenged broke the round, which uses an attempt. The note says so, and what the challenger wrote stays in the report.
	private static RoundVerdict CannotDecline(RoundVerdict declined)
	{
		string[] written = [.. new[] { declined.Note, declined.Report }.OfType<string>().Where(text => !string.IsNullOrWhiteSpace(text)).Select(text => text.Trim())];

		return RoundVerdict.Errored(PipelineWork.CannotDeclineNote, written.Length == 0 ? null : $"The challenger declined:\n\n{string.Join("\n\n", written)}");
	}
}
