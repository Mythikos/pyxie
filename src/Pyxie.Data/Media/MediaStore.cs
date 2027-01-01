using Microsoft.EntityFrameworkCore;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Persistence;

namespace Pyxie.Data.Media;

/// <summary>Media changes made inside the transaction that saves a card or finishes its round.</summary>
public static class MediaStore
{
	/// <summary>Applies an editor's entire context selection. The caller owns the card write lock and rolls back on refusal.</summary>
	/// <param name="context">The transaction's context.</param>
	/// <param name="cardId">The saved card.</param>
	/// <param name="originalCardId">Null when creating a card.</param>
	/// <param name="originalVersion">The version before this save.</param>
	/// <param name="edit">The desired selection.</param>
	/// <param name="now">The current UTC time.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A refusal, or null once the selection is saved.</returns>
	public static async Task<string?> ApplyEditAsync(ProjectDbContext context, int cardId, int? originalCardId, int? originalVersion, MediaEdit? edit, DateTime now, CancellationToken cancellationToken)
	{
		if (edit is null)
		{
			return null;
		}

		MediaUpload? upload = await context.MediaUploads.FirstOrDefaultAsync(item => item.Id == edit.UploadId, cancellationToken);
		if (upload is null || upload.ExpiresUtc <= now || upload.CardId != originalCardId || upload.CardVersion != originalVersion)
		{
			return "This card's upload session changed or expired. Reopen the card before saving.";
		}

		Guid[] ids = [.. edit.FileIds.Distinct()];
		if (ids.Length != edit.FileIds.Count || ids.Length > MediaLimits.MaxFiles)
		{
			return $"A card can have at most {MediaLimits.MaxFiles} context files, each selected once.";
		}

		List<MediaFile> selected = await context.MediaFiles.Where(file => ids.Contains(file.Id)).ToListAsync(cancellationToken);
		if (selected.Count != ids.Length || selected.Any(file => file.RoundId is not null || file.RemovedUtc is not null || (file.UploadId != upload.Id && (file.CardId != originalCardId || originalCardId is null))))
		{
			return "One of the selected files no longer belongs to this card's context. Reopen the card before saving.";
		}

		if (selected.Sum(file => file.Length) > MediaLimits.MaxBatchBytes)
		{
			return "A card's context files cannot exceed 1 GiB.";
		}

		List<MediaFile> current = await context.MediaFiles.Where(file => file.CardId == cardId && file.RoundId == null && file.RemovedUtc == null).ToListAsync(cancellationToken);
		bool changed = !current.Select(file => file.Id).ToHashSet().SetEquals(ids);
		foreach (MediaFile file in current.Where(file => !ids.Contains(file.Id)))
		{
			file.RemovedUtc = now;
		}

		foreach (MediaFile file in selected)
		{
			file.UploadId = null;
			file.CardId = cardId;
		}

		if (changed)
		{
			await context.Cards.Where(card => card.Id == cardId).ExecuteUpdateAsync(changes => changes.SetProperty(card => card.ResumeRound, (RoundKind?)null), cancellationToken);
		}

		await context.SaveChangesAsync(cancellationToken);
		context.MediaUploads.Remove(upload);
		await context.SaveChangesAsync(cancellationToken);
		return null;
	}

	/// <summary>Chooses the files for a round that is about to open. It gets the current user context, the files of the latest output-producing round of Work, Review, and Resolve, and the evidence of the card's challenges and proof checks. A finding, its proof, and a ruling can name a file any earlier one of those rounds attached, so their files are all candidates, but together they are held to <see cref="MediaLimits.MaxFiles"/> and <see cref="MediaLimits.MaxBatchBytes"/>, so a card that keeps being challenged does not hand ever more to every round. The files of the latest proven finding always come first, whatever followed it, and then the other rounds' files, newest round first; a file that does not fit is left out and only counted, and a smaller older one may still fit. A challenge round is given no file a review or a proof check produced, and the count leaves them out too, because the challenger is not told what the reviewer thought.</summary>
	/// <param name="card">The card with media and rounds loaded.</param>
	/// <param name="kind">The kind of the round the files are for.</param>
	/// <returns>The selection to record with the round.</returns>
	public static RoundMediaSelection InputsFor(WorkCard card, RoundKind kind)
	{
		MediaFile[] available = [.. card.MediaFiles.Where(file => file.RemovedUtc is null).OrderBy(file => file.CreatedUtc).ThenBy(file => file.Id)];
		ILookup<int?, MediaFile> outputs = available.ToLookup(file => file.RoundId);
		CardRound[] producers = [.. card.Rounds.Where(round => outputs.Contains(round.Id) && round.Kind.RunsAgent() && !(kind == RoundKind.Challenge && round.Kind.BelongsToReviewer())).OrderByDescending(round => round.Sequence)];

		IEnumerable<MediaFile> latest = producers.Where(round => !IsEvidence(round)).DistinctBy(round => round.Kind).SelectMany(round => outputs[round.Id]);
		HashSet<Guid> supplied = [.. outputs[null].Concat(latest).Select(file => file.Id)];

		int? findingId = card.Rounds.Where(round => round.Outcome == RoundOutcome.Challenged).MaxBy(round => round.Sequence)?.Id;
		MediaFile[] evidence = [.. producers.Where(IsEvidence).OrderByDescending(round => round.Id == findingId).SelectMany(round => outputs[round.Id])];
		int files = 0;
		long bytes = 0;
		int omittedFiles = 0;
		long omittedBytes = 0;
		foreach (MediaFile file in evidence)
		{
			// One round's output is within the limits by itself, but the proof the card waits on must not depend on that.
			if (file.RoundId == findingId || (files < MediaLimits.MaxFiles && bytes + file.Length <= MediaLimits.MaxBatchBytes))
			{
				supplied.Add(file.Id);
				files++;
				bytes += file.Length;
			}
			else
			{
				omittedFiles++;
				omittedBytes += file.Length;
			}
		}

		return new RoundMediaSelection([.. available.Where(file => supplied.Contains(file.Id))], omittedFiles, omittedBytes);
	}

	/// <summary>Records which of the files chosen for a round it runs without.</summary>
	/// <param name="context">The project's context.</param>
	/// <param name="roundId">The receiving round.</param>
	/// <param name="fileIds">The files whose stored bytes are missing or changed.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task completing once the record is saved.</returns>
	public static Task RecordUnavailableAsync(ProjectDbContext context, int roundId, IReadOnlyCollection<Guid> fileIds, CancellationToken cancellationToken)
	{
		return context.RoundMediaInputs.Where(input => input.RoundId == roundId && fileIds.Contains(input.MediaFileId)).ExecuteUpdateAsync(changes => changes.SetProperty(input => input.IsUnavailable, true), cancellationToken);
	}

	/// <summary>Adds validated, durable output metadata while the producing round is finalized. Replaying the same publication does nothing.</summary>
	/// <param name="context">The finalization transaction's context.</param>
	/// <param name="card">The producing card.</param>
	/// <param name="roundId">The round whose output is being recorded.</param>
	/// <param name="files">Files copied into permanent storage by the runtime.</param>
	public static void AddOutputs(ProjectDbContext context, WorkCard card, int roundId, IReadOnlyList<MediaFile> files)
	{
		foreach (MediaFile file in files)
		{
			if (file.CardId != card.Id || file.RoundId != roundId || file.UploadId is not null || string.IsNullOrWhiteSpace(file.PublicationKey) || file.Length < 0 || file.Length > MediaLimits.MaxFileBytes)
			{
				throw new InvalidOperationException("The runtime supplied media for a different round or without a valid publication.");
			}

			if (card.MediaFiles.Any(existing => existing.Id == file.Id || (existing.RoundId == roundId && existing.PublicationKey == file.PublicationKey)))
			{
				continue;
			}

			card.MediaFiles.Add(file);
			context.MediaFiles.Add(file);
		}
	}

	// Kept for as long as it fits instead of only from the latest round.
	private static bool IsEvidence(CardRound round)
	{
		return round.Kind is RoundKind.Challenge or RoundKind.ProofCheck;
	}
}
