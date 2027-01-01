using System.Text.Json;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Runtime.Media;
using Pyxie.Runtime.Orchestration;
using Pyxie.Runtime.Sandboxes;
using Pyxie.Runtime.Workspaces;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Orchestration;

public sealed class RoundExecutorMediaTests
{
	[Theory(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	[InlineData("completed", RoundResult.Succeeded)]
	[InlineData("errored", RoundResult.Errored)]
	[InlineData("blocked", RoundResult.Blocked)]
	public async Task AgentPublication_SurvivesItsRoundRegardlessOfWorkOutcome(string outcome, RoundResult expected)
	{
		await using RoundExecutorRig rig = await RoundExecutorRig.CreateAsync();
		string output = Path.Combine(WorkspaceLayout.SandboxFolder(rig.Runtime.ProjectFolder, RoundExecutorRig.CardId, SandboxNames.RoleName(SandboxRole.Worker)), "out", "media");
		string manifest = JsonSerializer.Serialize(new { version = 1, files = new[] { new { path = "files/capture.txt", name = "capture.txt" } } });
		AgentSnapshot agent = FakeHarnessAgent.Snapshot("Worker", HarnessKind.Other, "--write", "feature.txt=updated", "--write", $"{Path.Combine(output, "files", "capture.txt")}=terminal evidence", "--write", $"{Path.Combine(output, "manifest.json")}={manifest}", "--outcome", outcome, "--note", "Round result");
		(RoundVerdict verdict, _) = await rig.RunAsync(RoundKind.Work, agent);
		Assert.Equal(expected, verdict.Result);
		MediaFile file = Assert.Single(verdict.Media);
		Assert.Equal("terminal evidence", await File.ReadAllTextAsync(MediaPaths.Object(rig.Runtime.ProjectFolder, file.Id), TestContext.Current.CancellationToken));
		Assert.Equal(RoundExecutorRig.CardId, file.CardId);
		Assert.Equal(1, file.RoundId);
		if (expected == RoundResult.Succeeded)
		{
			Assert.Equal(await rig.GetBranchTipAsync(), file.Commit);
		}
		else
		{
			Assert.Null(file.Commit);
		}
	}

	[Theory(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	[InlineData(RoundKind.Review, "rejected", RoundResult.Failed)]
	[InlineData(RoundKind.Challenge, "challenged", RoundResult.Unproven)]
	[InlineData(RoundKind.Challenge, "errored", RoundResult.Errored)]
	[InlineData(RoundKind.ProofCheck, "upheld", RoundResult.Failed)]
	public async Task AgentPublication_OfARoundThatJudgesTheWork_CarriesTheCommitItJudgedWhateverTheResult(RoundKind kind, string outcome, RoundResult expected)
	{
		await using RoundExecutorRig rig = await RoundExecutorRig.CreateAsync();
		string judged = await rig.WorkAsync();
		string output = Path.Combine(WorkspaceLayout.SandboxFolder(rig.Runtime.ProjectFolder, RoundExecutorRig.CardId, SandboxNames.RoleName(SandboxRole.Review)), "out");
		AgentSnapshot agent = FakeHarnessAgent.Snapshot("Judge", HarnessKind.Other, "--attach", output, "evidence.txt", "exit code 1", "--outcome", outcome, "--note", "Round result");

		(RoundVerdict verdict, _) = await rig.RunAsync(kind, agent);

		Assert.Equal(expected, verdict.Result);
		MediaFile file = Assert.Single(verdict.Media);
		Assert.Equal(("evidence.txt", 2, judged), (file.Name, file.RoundId, file.Commit));
	}

	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task AnAttachmentProblemInAProvenFinding_IsAddedToItsReportAndLeavesTheProofAsItWas()
	{
		await using RoundExecutorRig rig = await RoundExecutorRig.CreateAsync();
		await rig.WorkAsync();
		string manifest = Path.Combine(WorkspaceLayout.SandboxFolder(rig.Runtime.ProjectFolder, RoundExecutorRig.CardId, SandboxNames.RoleName(SandboxRole.Review)), "out", "media", "manifest.json");
		AgentSnapshot agent = FakeHarnessAgent.Snapshot("Challenger", HarnessKind.Other, "--write", $"{manifest}=not json", "--outcome", "challenged", "--note", "broken", "--report", "the finding", "--proof", "the proof");

		(RoundVerdict verdict, _) = await rig.RunAsync(RoundKind.Challenge, agent);

		Assert.Equal((RoundResult.Failed, "the proof"), (verdict.Result, verdict.Proof));
		Assert.StartsWith("the finding\n\nMedia:\n", verdict.Report, StringComparison.Ordinal);
	}

	// Another program, such as a virus scanner, can hold the receipt while the round ends.
	[Fact(Timeout = RuntimeTestTimeouts.TestMilliseconds)]
	public async Task AReceiptThatCannotBeRead_LeavesTheAgentsFindingAndItsProof()
	{
		await using RoundExecutorRig rig = await RoundExecutorRig.CreateAsync();
		await rig.WorkAsync();
		string receipt = MediaPaths.Receipt(rig.Runtime.ProjectFolder, 2);
		Directory.CreateDirectory(Path.GetDirectoryName(receipt) ?? rig.Runtime.ProjectFolder);
		await using FileStream held = new(receipt, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
		string output = Path.Combine(WorkspaceLayout.SandboxFolder(rig.Runtime.ProjectFolder, RoundExecutorRig.CardId, SandboxNames.RoleName(SandboxRole.Review)), "out");
		AgentSnapshot agent = FakeHarnessAgent.Snapshot("Challenger", HarnessKind.Other, "--attach", output, "repro.sh", "exit 1", "--outcome", "challenged", "--note", "broken", "--report", "the finding", "--proof", "the proof");

		(RoundVerdict verdict, _) = await rig.RunAsync(RoundKind.Challenge, agent);

		Assert.Equal((RoundResult.Failed, "the proof"), (verdict.Result, verdict.Proof));
		Assert.Equal("the finding\n\nMedia:\nThis round's files could not all be collected. Any it published that are not attached to it are lost.", verdict.Report);
	}
}
