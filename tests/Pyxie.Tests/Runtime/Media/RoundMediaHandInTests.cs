using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Media;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Runtime.Media;
using Pyxie.Runtime.Sandboxes;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Media;

/// <summary>What a round finds in its input folder when everything is there, when stored files are gone or changed, and when evidence was left out for the limit.</summary>
public sealed class RoundMediaHandInTests
{
	private const string Finding = "It breaks";
	private const string Proof = "see repro.sh";
	private const string NotWritten = "The files for this round could not be written into its sandbox. Check the disk space and the permissions of the project's folder.";

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Theory]
	[InlineData(null)]
	[InlineData("tampered bytes")]
	[InlineData("longer than it was")]
	[InlineData("short")]
	public async Task HandIn_OfUserContext_CopiesItAndStopsTheRoundWhenItIsMissingOrChanged(string? damage)
	{
		await using MediaRig rig = new();
		CardMediaSession session = await rig.BeginAsync();
		MediaFile file = await rig.UploadAsync(session, "original bytes");
		CardInput input = await TestCardInput.CreateAsync(rig.Pipeline.Database, "Card");
		ResultAssert.Succeeded(await rig.Pipeline.Cards.CreateAsync(input with { Media = new MediaEdit(session.UploadId, [file.Id]) }, Token));
		PipelineWork work = await rig.Pipeline.ClaimAsync();

		string? problem = await HandInAsync(rig, work, "intact");

		Assert.Null(problem);
		Assert.Equal("original bytes", await File.ReadAllTextAsync(HandedPath(rig, "intact", file), Token));
		using JsonDocument manifest = await ReadManifestAsync(rig, "intact");
		Assert.Equal("User context", Assert.Single(manifest.RootElement.GetProperty("files").EnumerateArray().ToArray()).GetProperty("source").GetString());
		Assert.Empty(manifest.RootElement.GetProperty("notSupplied").EnumerateArray());
		Assert.Equal(JsonValueKind.Null, manifest.RootElement.GetProperty("omittedEvidence").ValueKind);

		await DamageAsync(rig, file, damage);
		SandboxException stopped = await Assert.ThrowsAsync<SandboxException>(() => HandInAsync(rig, work, "damaged"));

		Assert.Contains("remove it from the card's context", stopped.Message, StringComparison.Ordinal);
		Assert.False(File.Exists(HandedPath(rig, "damaged", file)), "An unverified copy must not be left.");
	}

	[Theory]
	[InlineData(RoundResult.Failed, null)]
	[InlineData(RoundResult.Failed, "exit 2")]
	[InlineData(RoundResult.Succeeded, null)]
	[InlineData(RoundResult.Succeeded, "exit 2")]
	public async Task HandIn_WhenAnEarlierProofFileIsGoneOrChanged_ListsItAndLetsTheRoundRunHoweverTheFindingWasRuled(RoundResult ruling, string? damage)
	{
		await using MediaRig rig = new();
		PipelineWork challenge = await ClaimChallengeAsync(rig);
		(PipelineWork check, MediaFile[] files) = await FinishAsync(rig, challenge, RoundResult.Failed, ("repro.sh", "exit 1"), ("log.txt", "intact"));
		PipelineWork? next = await rig.Pipeline.RecordAsync(check, ruling, "Ruled");
		Assert.NotNull(next);
		PipelineWork work = next.Kind == RoundKind.Merge ? await rig.Pipeline.ConflictAsync(next) : next;
		Assert.Equal(RoundKind.Work, work.Kind);
		await DamageAsync(rig, files[0], damage);

		string? problem = await HandInAsync(rig, work);

		Assert.Equal($"Not supplied to this round, because the stored file is missing or changed: 'repro.sh' from round {challenge.Sequence}.", problem);
		Assert.False(File.Exists(HandedPath(rig, "in", files[0])), "An unverified copy must not be left.");
		Assert.Equal("intact", await File.ReadAllTextAsync(HandedPath(rig, "in", files[1]), Token));
		using JsonDocument manifest = await ReadManifestAsync(rig);
		Assert.Equal("log.txt", Assert.Single(manifest.RootElement.GetProperty("files").EnumerateArray().ToArray()).GetProperty("name").GetString());
		JsonElement missing = Assert.Single(manifest.RootElement.GetProperty("notSupplied").EnumerateArray().ToArray());
		Assert.Equal(("repro.sh", "About repro.sh", $"Agent output from round {challenge.Sequence}", "unavailable"), (missing.GetProperty("name").GetString(), missing.GetProperty("caption").GetString(), missing.GetProperty("source").GetString(), missing.GetProperty("reason").GetString()));
	}

	[Fact]
	public async Task HandIn_WhenTheLatestWorkOutputIsGone_LetsTheReviewRun()
	{
		await using MediaRig rig = new();
		await rig.Pipeline.CreateCardAsync("Card", reviewerAgentId: TestData.DefaultAgent);
		PipelineWork work = await rig.Pipeline.ClaimAsync();
		(PipelineWork review, MediaFile[] files) = await FinishAsync(rig, work, RoundResult.Succeeded, ("shot.png", "pixels"));
		Assert.Equal(RoundKind.Review, review.Kind);
		await DamageAsync(rig, files[0], content: null);

		Assert.Contains("'shot.png'", await HandInAsync(rig, review), StringComparison.Ordinal);
	}

	[Fact]
	public async Task HandIn_WhenTheCopyCannotBeWritten_StopsTheRoundInsteadOfCallingTheFileUnavailable()
	{
		await using MediaRig rig = new();
		PipelineWork challenge = await ClaimChallengeAsync(rig);
		(PipelineWork check, MediaFile[] files) = await FinishAsync(rig, challenge, RoundResult.Failed, ("repro.sh", "exit 1"));
		Directory.CreateDirectory(HandedPath(rig, "in", files[0]));

		SandboxException stopped = await Assert.ThrowsAsync<SandboxException>(() => HandInAsync(rig, check));

		Assert.Equal(NotWritten, stopped.Message);
		Assert.False(File.Exists(Path.Combine(rig.Folder, "in", "media", "manifest.json")), "The round must not be handed a manifest.");
	}

	[Fact]
	public async Task HandIn_CountsWhatWasLeftOutForTheLimitAsItWasRecordedWhenTheRoundOpened()
	{
		await using MediaRig rig = new();
		PipelineWork first = await ClaimChallengeAsync(rig);
		PipelineWork second = await RecordLargeFilesAsync(rig, first, "older.bin");
		PipelineWork third = await RecordLargeFilesAsync(rig, second, "newer-1.bin", "newer-2.bin", "newer-3.bin", "newer-4.bin");
		Assert.Equal(RoundKind.Challenge, third.Kind);

		await using (ProjectDbContext context = rig.Pipeline.Database.CreateContext())
		{
			Assert.Equal(["newer-1.bin", "newer-2.bin", "newer-3.bin", "newer-4.bin"], await context.RoundMediaInputs.Where(input => input.RoundId == third.RoundId).Select(input => input.File.Name).Order().ToListAsync(Token));
			CardRound round = await context.Rounds.SingleAsync(existing => existing.Id == third.RoundId, Token);
			Assert.Equal((1, MediaLimits.MaxFileBytes), (round.OmittedEvidenceFiles, round.OmittedEvidenceBytes));
		}

		// None of the files has bytes: the one over the limit must not even be looked for, so only the others are unavailable, and the round runs all the same.
		string? problem = await HandInAsync(rig, third);

		Assert.Contains("'newer-4.bin'", problem, StringComparison.Ordinal);
		Assert.DoesNotContain("older.bin", problem, StringComparison.Ordinal);
		using JsonDocument manifest = await ReadManifestAsync(rig);
		Assert.Empty(manifest.RootElement.GetProperty("files").EnumerateArray());
		Assert.Equal([("newer-1.bin", "unavailable"), ("newer-2.bin", "unavailable"), ("newer-3.bin", "unavailable"), ("newer-4.bin", "unavailable")], manifest.RootElement.GetProperty("notSupplied").EnumerateArray().Select(file => (file.GetProperty("name").GetString() ?? string.Empty, file.GetProperty("reason").GetString() ?? string.Empty)).Order());
		JsonElement omitted = manifest.RootElement.GetProperty("omittedEvidence");
		Assert.Equal((1, MediaLimits.MaxFileBytes, "over the limit"), (omitted.GetProperty("fileCount").GetInt32(), omitted.GetProperty("totalBytes").GetInt64(), omitted.GetProperty("reason").GetString()));
	}

	[Fact]
	public async Task HandIn_KeepsAReviewersFilesOutOfWhatTheChallengerIsShown()
	{
		await using MediaRig rig = new();
		PipelineWork challenge = await ClaimChallengeAsync(rig);
		(PipelineWork check, MediaFile[] proof) = await FinishAsync(rig, challenge, RoundResult.Failed, ("repro.sh", "exit 1"));
		(PipelineWork work, MediaFile[] ruling) = await FinishAsync(rig, check, RoundResult.Failed, ("ruling.txt", "why"), ("verdict.txt", "valid"));
		foreach (MediaFile file in proof.Concat(ruling))
		{
			await DamageAsync(rig, file, content: null);
		}

		// The worker itself may know; its report, which the next challenger reads, says nothing of them.
		string? problem = await HandInAsync(rig, work, "work");
		Assert.EndsWith($": 'repro.sh' from round {challenge.Sequence}.", problem, StringComparison.Ordinal);
		using (JsonDocument manifest = await ReadManifestAsync(rig, "work"))
		{
			Assert.Equal(3, manifest.RootElement.GetProperty("notSupplied").GetArrayLength());
		}

		PipelineWork next = await rig.Pipeline.AdvanceToAsync(work, RoundKind.Challenge);
		problem = await HandInAsync(rig, next, "challenge");
		Assert.EndsWith($": 'repro.sh' from round {challenge.Sequence}.", problem, StringComparison.Ordinal);
		string handed = await File.ReadAllTextAsync(Path.Combine(rig.Folder, "challenge", "media", "manifest.json"), Token);
		Assert.Contains("repro.sh", handed, StringComparison.Ordinal);
		Assert.DoesNotContain("ruling.txt", handed, StringComparison.Ordinal);
		Assert.DoesNotContain("verdict.txt", handed, StringComparison.Ordinal);
	}

	[Fact]
	public async Task HandIn_OfAWorkRoundThatMissesOnlyAReviewersFiles_ListsThemForTheWorkerAndSaysNothingInTheReport()
	{
		await using MediaRig rig = new();
		PipelineWork challenge = await ClaimChallengeAsync(rig);
		PipelineWork check = (await FinishAsync(rig, challenge, RoundResult.Failed)).Next;
		(PipelineWork work, MediaFile[] ruling) = await FinishAsync(rig, check, RoundResult.Failed, ("ruling.txt", "why"));
		await DamageAsync(rig, ruling[0], content: null);

		Assert.Null(await HandInAsync(rig, work));
		Assert.Contains("ruling.txt", await rig.ReadManifestAsync(), StringComparison.Ordinal);

		// People see it in the card's history, which no briefing is made from.
		IReadOnlyList<CardRound> history = ResultAssert.Succeeded(await rig.Pipeline.Cards.GetHistoryAsync(work.CardId, Token));
		Assert.Equal([(work.RoundId, "ruling.txt", true)], history.SelectMany(round => round.MediaInputs).Select(input => (input.RoundId, input.File.Name, input.IsUnavailable)));
		PipelineWork next = await rig.Pipeline.AdvanceToAsync(work, RoundKind.Challenge);
		Assert.DoesNotContain("ruling.txt", next.Briefing, StringComparison.Ordinal);
	}

	// The worker's round is stopped while its files are written, which a reviewer's file can cause and so can any other. The note goes into the history the challenger is shown.
	[Fact]
	public async Task AHandInThatCannotBeWritten_LeavesTheNextChallengeTheSameBriefingWithAndWithoutAReviewersFile()
	{
		string with = await BriefChallengeAfterAFailedHandInAsync(reviewerAttaches: true);
		string without = await BriefChallengeAfterAFailedHandInAsync(reviewerAttaches: false);

		Assert.Contains(NotWritten, with, StringComparison.Ordinal);
		Assert.Equal(without, with);
	}

	[Fact]
	public async Task HandIn_WhenManyFilesAreGone_NamesOnlySomeInTheReportAndAllInTheManifest()
	{
		await using MediaRig rig = new();
		PipelineWork challenge = await ClaimChallengeAsync(rig);
		(PipelineWork check, MediaFile[] files) = await FinishAsync(rig, challenge, RoundResult.Failed, [.. Enumerable.Range(1, 13).Select(number => ($"file-{number:00}.txt", "content"))]);
		foreach (MediaFile file in files)
		{
			await DamageAsync(rig, file, content: null);
		}

		string? problem = await HandInAsync(rig, check);

		Assert.NotNull(problem);
		Assert.Equal(10, problem.Split("'file-").Length - 1);
		Assert.EndsWith(", 3 more.", problem, StringComparison.Ordinal);
		using JsonDocument manifest = await ReadManifestAsync(rig);
		Assert.Equal(13, manifest.RootElement.GetProperty("notSupplied").GetArrayLength());
	}

	[Fact]
	public async Task ABlockedProofCheck_AfterItsFileIsRestoredAndTheCardRetried_OpensAgainWithTheFile()
	{
		await using MediaRig rig = new();
		(WorkCard card, MediaFile file) = await BlockProofCheckAsync(rig);

		await File.WriteAllTextAsync(MediaPaths.Object(rig.Folder, file.Id), "exit 1", Token);
		ResultAssert.Succeeded(await rig.Pipeline.Cards.RetryAsync(card.Id, Token));
		PipelineWork resumed = await rig.Pipeline.ClaimAsync();

		Assert.Equal(RoundKind.ProofCheck, resumed.Kind);
		Assert.Null(await HandInAsync(rig, resumed));
		Assert.Equal("exit 1", await File.ReadAllTextAsync(HandedPath(rig, "in", file), Token));
	}

	[Theory]
	[InlineData("task")]
	[InlineData("context")]
	[InlineData("another reviewer")]
	[InlineData("no reviewer")]
	public async Task ABlockedProofCheck_AfterTheCardIsEdited_StartsAgainAtWorkWithTheFindingAndItsProof(string edit)
	{
		await using MediaRig rig = new();
		(WorkCard card, _) = await BlockProofCheckAsync(rig);
		CardInput input = InputOf(card);
		switch (edit)
		{
			case "task":
				input = input with { Description = "Something else" };
				break;
			case "context":
				CardMediaSession session = await rig.BeginAsync(card);
				MediaFile context = await rig.UploadAsync(session);
				input = input with { Media = new MediaEdit(session.UploadId, [context.Id]) };
				break;
			case "another reviewer":
				input = input with { ReviewerAgentId = (await TestData.AddAgentAsync(rig.Pipeline.Database, "Second reviewer", canWork: false, canReview: true)).Id };
				break;
			default:
				input = input with { ReviewerAgentId = null };
				break;
		}

		ResultAssert.Succeeded(await rig.Pipeline.Cards.UpdateAsync(card.Id, input, Token));
		ResultAssert.Succeeded(await rig.Pipeline.Cards.RetryAsync(card.Id, Token));
		PipelineWork resumed = await rig.Pipeline.ClaimAsync();

		Assert.Equal(RoundKind.Work, resumed.Kind);
		string reason = BriefingSections.GetUntil(resumed.Briefing ?? string.Empty, "Why this card came back", "History");
		Assert.Contains(Finding, reason, StringComparison.Ordinal);
		Assert.Contains(Proof, reason, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ABlockedProofCheck_AfterTheCardIsSetToNever_StillOpensAgain()
	{
		await using MediaRig rig = new();
		(WorkCard card, _) = await BlockProofCheckAsync(rig);

		ResultAssert.Succeeded(await rig.Pipeline.Cards.UpdateAsync(card.Id, InputOf(card) with { Challenge = CardChallenge.Never }, Token));
		ResultAssert.Succeeded(await rig.Pipeline.Cards.RetryAsync(card.Id, Token));

		Assert.Equal(RoundKind.ProofCheck, (await rig.Pipeline.ClaimAsync()).Kind);
	}

	private static async Task<string> BriefChallengeAfterAFailedHandInAsync(bool reviewerAttaches)
	{
		await using MediaRig rig = new();
		await rig.Pipeline.AddChallengerAsync();
		WorkCard card = await rig.Pipeline.CreateCardAsync("Card", reviewerAgentId: TestData.DefaultAgent);
		PipelineWork review = await rig.Pipeline.ClaimAtAsync(RoundKind.Review);
		(PipelineWork work, MediaFile[] files) = await FinishAsync(rig, review, RoundResult.Failed, reviewerAttaches ? [("rejected-for-sql-injection.png", "pixels")] : []);
		Assert.Equal(RoundKind.Work, work.Kind);

		// A folder stands where the reviewer's file goes, or where the manifest goes when there is no such file.
		Directory.CreateDirectory(reviewerAttaches ? HandedPath(rig, "in", files[0]) : Path.Combine(rig.Folder, "in", "media", "manifest.json"));
		SandboxException stopped = await Assert.ThrowsAsync<SandboxException>(() => HandInAsync(rig, work));
		Assert.Null(await rig.Pipeline.RecordAsync(work, RoundResult.Blocked, stopped.Message));
		ResultAssert.Succeeded(await rig.Pipeline.Cards.RetryAsync(card.Id, Token));
		PipelineWork resumed = await rig.Pipeline.ClaimAsync();
		Assert.Equal(RoundKind.Work, resumed.Kind);

		return (await rig.Pipeline.AdvanceToAsync(resumed, RoundKind.Challenge)).Briefing ?? string.Empty;
	}

	// A card whose proof check could not judge the finding without the challenger's file, which is gone.
	private static async Task<(WorkCard Card, MediaFile File)> BlockProofCheckAsync(MediaRig rig)
	{
		PipelineWork challenge = await ClaimChallengeAsync(rig);
		(PipelineWork check, MediaFile[] files) = await FinishAsync(rig, challenge, RoundResult.Failed, ("repro.sh", "exit 1"));
		Assert.Equal(RoundKind.ProofCheck, check.Kind);
		await DamageAsync(rig, files[0], content: null);
		Assert.Null(await rig.Pipeline.RecordAsync(check, RoundResult.Blocked, "repro.sh is missing"));
		WorkCard card = ResultAssert.Succeeded(await rig.Pipeline.Cards.GetAsync(check.CardId, Token));
		Assert.Equal((CardState.Error, RoundKind.ProofCheck), (card.State, card.ResumeRound));

		return (card, files[0]);
	}

	private static CardInput InputOf(WorkCard card)
	{
		return TestCardInput.Create(card.Name, card.CategoryId, card.WorkerAgentId, card.ReviewerAgentId, card.Description, card.AttemptLimit) with { ExpectedVersion = card.Version };
	}

	private static async Task<PipelineWork> ClaimChallengeAsync(MediaRig rig)
	{
		await rig.Pipeline.AddChallengerAsync();
		await rig.Pipeline.CreateCardAsync("Card", reviewerAgentId: TestData.DefaultAgent);

		return await rig.Pipeline.ClaimAtAsync(RoundKind.Challenge);
	}

	// Publishes files as the round's agent would and records the result, which opens the next round.
	private static async Task<(PipelineWork Next, MediaFile[] Files)> FinishAsync(MediaRig rig, PipelineWork work, RoundResult result, params (string Name, string Content)[] files)
	{
		string output = Path.Combine(rig.Folder, $"out-{work.RoundId}");
		Directory.CreateDirectory(Path.Combine(output, "media", "files"));
		foreach ((string name, string content) in files)
		{
			await File.WriteAllTextAsync(Path.Combine(output, "media", "files", name), content, Token);
		}

		MediaManifest manifest = new() { Files = [.. files.Select(file => new MediaManifestEntry { Path = $"files/{file.Name}", Name = file.Name, Caption = $"About {file.Name}" })] };
		await File.WriteAllTextAsync(Path.Combine(output, "media", "manifest.json"), JsonSerializer.Serialize(manifest, JsonSerializerOptions.Web), Token);
		MediaCollection collected = await rig.Rounds.CollectAsync(rig.Project, work.CardId, work.RoundId, output, null, Token);
		Assert.Empty(collected.Problems);
		RoundReport report = new(Finding, null) { Proof = work.Kind == RoundKind.Challenge && result == RoundResult.Failed ? Proof : null, Media = collected.Files };
		PipelineWork? next = ResultAssert.SucceededWithOptionalValue(await rig.Pipeline.Pipeline.RecordResultAsync(work.RoundId, result, report, Token));
		Assert.NotNull(next);

		return (next, [.. collected.Files]);
	}

	// Only the files' records are stored, so a test does not write hundreds of megabytes.
	private static async Task<PipelineWork> RecordLargeFilesAsync(MediaRig rig, PipelineWork work, params string[] names)
	{
		IReadOnlyList<MediaFile> files = rig.Publish(work, MediaLimits.MaxFileBytes, caption: null, names);
		PipelineWork? next = ResultAssert.SucceededWithOptionalValue(await rig.Pipeline.Pipeline.RecordResultAsync(work.RoundId, RoundResult.Errored, new RoundReport("Broke", null) { Media = files }, Token));
		Assert.NotNull(next);

		return next;
	}

	private static async Task DamageAsync(MediaRig rig, MediaFile file, string? content)
	{
		string path = MediaPaths.Object(rig.Folder, file.Id);
		if (content is null)
		{
			File.Delete(path);
			return;
		}

		await File.WriteAllTextAsync(path, content, Token);
	}

	private static async Task<string?> HandInAsync(MediaRig rig, PipelineWork work, string folder = "in")
	{
		return await rig.HandInAsync(work, folder);
	}

	private static string HandedPath(MediaRig rig, string folder, MediaFile file)
	{
		return Path.Combine(rig.Folder, folder, "media", "files", file.Id.ToString("N"));
	}

	private static async Task<JsonDocument> ReadManifestAsync(MediaRig rig, string folder = "in")
	{
		return JsonDocument.Parse(await rig.ReadManifestAsync(folder));
	}
}
