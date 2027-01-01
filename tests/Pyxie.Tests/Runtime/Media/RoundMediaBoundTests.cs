using System.Security.Cryptography;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Media;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services.Inputs;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Runtime.Media;
using Pyxie.Tests.Support;

using Xunit;

namespace Pyxie.Tests.Runtime.Media;

/// <summary>However often a card is challenged, what each round records, is handed, and reads of the card's media stays bounded.</summary>
public sealed class RoundMediaBoundTests
{
	private const int InterruptedRounds = 120;

	// The person's context, the latest Work, Review, and Resolve output, and the evidence, each at most MediaLimits.MaxFiles.
	private const int MaxChosenFiles = 5 * MediaLimits.MaxFiles;

	private static readonly string s_longestName = new('\u00e9', MediaLimits.MaxNameLength);
	private static readonly string s_longestCaption = new('\u00e9', MediaLimits.MaxCaptionLength);

	private static CancellationToken Token => TestContext.Current.CancellationToken;

	[Fact]
	public async Task AfterHundredsOfEvidenceRounds_EveryRoundRecordsABoundedSelectionAndHistoryKeepsEveryFile()
	{
		await using MediaRig rig = new();
		PipelineWork work = await InterruptManyTimesAsync(rig, await ClaimChallengeAsync(rig));
		work = await FinishAsync(rig, work, RoundResult.Failed, "proof-1", "proof-2", "proof-3");
		Assert.Equal(RoundKind.ProofCheck, work.Kind);
		work = await InterruptManyTimesAsync(rig, work);

		await using ProjectDbContext context = rig.Pipeline.Database.CreateContext();
		List<int> recorded = await context.Rounds.Select(round => round.MediaInputs.Count).ToListAsync(Token);
		Assert.True(recorded.Count > 2 * InterruptedRounds, $"Only {recorded.Count} rounds ran.");
		Assert.Equal(MediaLimits.MaxFiles, recorded.Max());
		Assert.True(recorded.Sum() <= recorded.Count * MediaLimits.MaxFiles, $"{recorded.Sum()} selections are more than a fixed number for each of {recorded.Count} rounds.");

		int published = (2 * 2 * InterruptedRounds) + 3;
		CardRound last = await context.Rounds.SingleAsync(round => round.Id == work.RoundId, Token);
		Assert.Equal((published - MediaLimits.MaxFiles, published - MediaLimits.MaxFiles), (last.OmittedEvidenceFiles, last.OmittedEvidenceBytes));
		Assert.Equal(3, await context.RoundMediaInputs.CountAsync(input => input.RoundId == work.RoundId && input.File.Name.StartsWith("proof-"), Token));
		Assert.Equal(published, ResultAssert.Succeeded(await rig.Cards.ListAsync(rig.Project.Id, work.CardId, Token)).Count);
	}

	[Fact]
	public async Task TheManifest_WithTheLongestNamesAndCaptionsOfEscapedCharactersInEverySlot_StaysUnderAFixedSize()
	{
		await using MediaRig rig = new();
		await rig.Pipeline.AddMergerAsync();
		await rig.Pipeline.AddChallengerAsync();
		CardMediaSession session = await rig.BeginAsync();
		List<Guid> contextFiles = [];
		for (int file = 0; file < MediaLimits.MaxFiles; file++)
		{
			contextFiles.Add((await rig.UploadAsync(session, name: s_longestName)).Id);
		}

		CardInput input = await TestCardInput.CreateAsync(rig.Pipeline.Database, "Card", reviewerAgentId: TestData.DefaultAgent);
		ResultAssert.Succeeded(await rig.Pipeline.Cards.CreateAsync(input with { Media = new MediaEdit(session.UploadId, contextFiles) }, Token));
		PipelineWork work = await FinishLargestAsync(rig, await rig.Pipeline.ClaimAsync(), RoundResult.Succeeded);
		work = await FinishLargestAsync(rig, work, RoundResult.Succeeded);
		for (int round = 0; round < 3; round++)
		{
			work = await FinishLargestAsync(rig, work, RoundResult.Errored);
		}

		work = await rig.Pipeline.ConflictAsync(await rig.Pipeline.AdvanceToAsync(work, RoundKind.Merge));
		Assert.Equal(RoundKind.Resolve, work.Kind);
		work = await FinishLargestAsync(rig, work, RoundResult.Succeeded);
		Assert.Equal(RoundKind.Review, work.Kind);

		await using ProjectDbContext context = rig.Pipeline.Database.CreateContext();
		await context.MediaFiles.Where(file => file.RoundId == null).ExecuteUpdateAsync(changes => changes.SetProperty(file => file.Caption, s_longestCaption), Token);
		Assert.Null(await rig.HandInAsync(work));

		Assert.Equal(MaxChosenFiles, await context.RoundMediaInputs.CountAsync(input => input.RoundId == work.RoundId, Token));
		string manifest = await rig.ReadManifestAsync();
		using JsonDocument parsed = JsonDocument.Parse(manifest);
		Assert.Equal(MaxChosenFiles, parsed.RootElement.GetProperty("files").GetArrayLength());
		Assert.Contains("\"fileCount\": 100", manifest, StringComparison.Ordinal);

		// A character JSON escapes takes six; the rest of an entry is fixed.
		int escaped = 6 * (MediaLimits.MaxNameLength + MediaLimits.MaxCaptionLength);
		Assert.InRange(manifest.Length, MaxChosenFiles * escaped, 2 * 1024 * 1024);
	}

	[Fact]
	public async Task AChallengeRound_RecordsAndIsHandedTheSameWhetherOrNotTheReviewerProducedFiles()
	{
		(string Inputs, string Manifest, string? WorkReport, string? Report) without = await ChallengeAfterReviewerFilesAsync(reviewerFiles: 0);
		(string Inputs, string Manifest, string? WorkReport, string? Report) with = await ChallengeAfterReviewerFilesAsync(reviewerFiles: MediaLimits.MaxFiles);

		Assert.Contains("50 left out", without.Inputs, StringComparison.Ordinal);
		Assert.Contains("\"fileCount\": 50", without.Manifest, StringComparison.Ordinal);
		Assert.Equal(without, with);
	}

	[Fact]
	public async Task HandIn_ReadsNoBriefingReportOrProof()
	{
		CommandRecorder recorder = new();
		await using MediaRig rig = new(options: null, clock: null, recorder);
		PipelineWork check = await FinishAsync(rig, await ClaimChallengeAsync(rig), RoundResult.Failed, "repro.sh");
		recorder.Clear();

		Assert.NotNull(await rig.HandInAsync(check));

		Assert.Contains(recorder.Queries, query => query.Contains("\"Rounds\"", StringComparison.Ordinal));
		Assert.All(["Briefing", "Report", "Proof", "LaunchMessage"], column => Assert.DoesNotContain(recorder.Queries, query => query.Contains($"\"{column}\"", StringComparison.Ordinal)));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ThePipeline_NeverReadsACardsRoundsOncePerFile(bool interrupt)
	{
		CommandRecorder recorder = new();
		await using MediaRig rig = new(options: null, clock: null, recorder);
		PipelineWork check = await FinishAsync(rig, await ClaimChallengeAsync(rig), RoundResult.Failed, "repro.sh");
		recorder.Clear();

		if (interrupt)
		{
			ResultAssert.Succeeded(await rig.Pipeline.Pipeline.InterruptAsync(check.RoundId, new RoundReport("Stopped", null) { Media = rig.Publish(check, 1, null, "ruling.txt") }, Token));
			await rig.Pipeline.ClaimAsync();
		}
		else
		{
			await FinishAsync(rig, check, RoundResult.Failed, "ruling.txt");
		}

		Assert.Contains(recorder.Queries, query => query.Contains("FROM \"MediaFiles\"", StringComparison.Ordinal));
		Assert.DoesNotContain(recorder.Queries, query => query.Contains("\"Rounds\"", StringComparison.Ordinal) && query.Contains("\"MediaFiles\"", StringComparison.Ordinal));
	}

	// The same history twice, but for the files of the reviewer: a finding upheld, the work done again, and the next challenge opened and handed its files.
	private static async Task<(string Inputs, string Manifest, string? WorkReport, string? Report)> ChallengeAfterReviewerFilesAsync(int reviewerFiles)
	{
		string[] reviewed = [.. Enumerable.Range(1, reviewerFiles).Select(number => $"reviewer-{number}")];
		await using MediaRig rig = new();
		PipelineWork review = await rig.Pipeline.AdvanceToAsync(await ClaimWorkAsync(rig), RoundKind.Review);
		PipelineWork challenge = await FinishAsync(rig, review, RoundResult.Succeeded, reviewed);
		challenge = await FinishAsync(rig, challenge, RoundResult.Errored, [.. Enumerable.Range(1, MediaLimits.MaxFiles).Select(number => $"older-{number}")]);
		PipelineWork check = await FinishAsync(rig, challenge, RoundResult.Failed, [.. Enumerable.Range(1, MediaLimits.MaxFiles).Select(number => $"proof-{number}")]);
		PipelineWork work = await FinishAsync(rig, check, RoundResult.Failed, reviewed);
		string? workReport = await rig.HandInAsync(work, "work");
		review = await rig.Pipeline.AdvanceToAsync(work, RoundKind.Review);
		PipelineWork next = await FinishAsync(rig, review, RoundResult.Succeeded, reviewed);
		Assert.Equal(RoundKind.Challenge, next.Kind);
		string? report = await rig.HandInAsync(next);

		await using ProjectDbContext context = rig.Pipeline.Database.CreateContext();
		List<string> names = await context.RoundMediaInputs.Where(input => input.RoundId == next.RoundId).OrderBy(input => input.File.CreatedUtc).Select(input => input.File.Name).ToListAsync(Token);
		CardRound round = await context.Rounds.SingleAsync(existing => existing.Id == next.RoundId, Token);

		return ($"{string.Join(',', names)}; {round.OmittedEvidenceFiles} left out, {round.OmittedEvidenceBytes} bytes", await rig.ReadManifestAsync(), workReport, report);
	}

	private static async Task<PipelineWork> ClaimWorkAsync(MediaRig rig)
	{
		await rig.Pipeline.AddChallengerAsync();
		await rig.Pipeline.CreateCardAsync("Card", reviewerAgentId: TestData.DefaultAgent, attemptLimit: 10);

		return await rig.Pipeline.ClaimAsync();
	}

	private static async Task<PipelineWork> ClaimChallengeAsync(MediaRig rig)
	{
		return await rig.Pipeline.AdvanceToAsync(await ClaimWorkAsync(rig), RoundKind.Challenge);
	}

	// Every interrupted round publishes two files of one byte and is opened again.
	private static async Task<PipelineWork> InterruptManyTimesAsync(MediaRig rig, PipelineWork work)
	{
		for (int round = 0; round < InterruptedRounds; round++)
		{
			ResultAssert.Succeeded(await rig.Pipeline.Pipeline.InterruptAsync(work.RoundId, new RoundReport("Stopped", null) { Media = rig.Publish(work, 1, null, "a", "b") }, Token));
			work = await rig.Pipeline.ClaimAsync();
		}

		return work;
	}

	private static async Task<PipelineWork> FinishAsync(MediaRig rig, PipelineWork work, RoundResult result, params string[] names)
	{
		return await RecordAsync(rig, work, result, rig.Publish(work, 1, null, names));
	}

	// The files have bytes, because a file that is supplied takes more of the manifest than one that is not.
	private static async Task<PipelineWork> FinishLargestAsync(MediaRig rig, PipelineWork work, RoundResult result)
	{
		IReadOnlyList<MediaFile> files = rig.Publish(work, 1, s_longestCaption, [.. Enumerable.Repeat(s_longestName, MediaLimits.MaxFiles)]);
		foreach (MediaFile file in files)
		{
			file.Sha256 = Convert.ToHexString(SHA256.HashData("x"u8));
			await File.WriteAllTextAsync(MediaPaths.Object(rig.Folder, file.Id), "x", Token);
		}

		return await RecordAsync(rig, work, result, files);
	}

	private static async Task<PipelineWork> RecordAsync(MediaRig rig, PipelineWork work, RoundResult result, IReadOnlyList<MediaFile> files)
	{
		string? proof = work.Kind == RoundKind.Challenge && result == RoundResult.Failed ? "see repro.sh" : null;
		PipelineWork? next = ResultAssert.SucceededWithOptionalValue(await rig.Pipeline.Pipeline.RecordResultAsync(work.RoundId, result, new RoundReport("Noted", null) { Proof = proof, Media = files }, Token));
		Assert.NotNull(next);

		return next;
	}
}
