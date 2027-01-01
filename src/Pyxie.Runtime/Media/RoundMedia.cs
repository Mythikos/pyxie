using System.Security.Cryptography;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using Pyxie.Data.Entities;
using Pyxie.Data.Enums;
using Pyxie.Data.Media;
using Pyxie.Data.Persistence;
using Pyxie.Data.Services.Results;
using Pyxie.Runtime.Sandboxes;

namespace Pyxie.Runtime.Media;

/// <summary>Hands immutable input snapshots into sandboxes and takes explicit publications into durable project storage.</summary>
public sealed class RoundMedia
{
	private const int MaxManifestBytes = 128 * 1024;
	private const int CopyBufferBytes = 128 * 1024;

	// How many unavailable files a round's report names.
	private const int MaxNamedFiles = 10;

	// Long enough for a full batch on a slow disk. Other rounds wait for the storage meanwhile, so it still has an end.
	private static readonly TimeSpan s_collectionLimit = TimeSpan.FromMinutes(5);

	private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
	private readonly IProjectDbContextSource _contexts;
	private readonly MediaStorage _storage;
	private readonly TimeProvider _clock;

	/// <summary>Initializes media exchange.</summary>
	/// <param name="contexts">Creates pinned project contexts.</param>
	/// <param name="storage">The private object store.</param>
	/// <param name="clock">The clock that bounds a collection.</param>
	public RoundMedia(IProjectDbContextSource contexts, MediaStorage storage, TimeProvider clock)
	{
		_contexts = contexts;
		_storage = storage;
		_clock = clock;
	}

	/// <summary>Copies and verifies the input snapshot recorded when the round opened. Agent output whose stored bytes are missing or changed does not stop the round, because nobody can take it off the card: the manifest lists it as not supplied, the round's record of its files says so, and its receipt gets a line for its report, where it survives however the round ends. User context does stop it, because a person can restore or remove it.</summary>
	/// <param name="project">The captured project.</param>
	/// <param name="roundId">The receiving round.</param>
	/// <param name="kind">The receiving round's kind.</param>
	/// <param name="sandbox">The round's sandbox.</param>
	/// <param name="cancellationToken">A token to cancel copying.</param>
	/// <returns>A task completing once the files and their manifest are in the sandbox's input folder.</returns>
	/// <exception cref="SandboxException">User context is unavailable, or a file could not be written into the sandbox.</exception>
	public async Task HandInAsync(Project project, int roundId, RoundKind kind, ISandbox sandbox, CancellationToken cancellationToken)
	{
		await using ProjectDbContext context = _contexts.CreateFor(project);
		List<RoundMediaInput> inputs = await context.RoundMediaInputs.AsNoTracking().Include(input => input.File).Where(input => input.RoundId == roundId).OrderBy(input => input.File.CreatedUtc).ThenBy(input => input.MediaFileId).ToListAsync(cancellationToken);

		// The manifest names a round as the briefing does, by its sequence on the card, so files with one name from two rounds can be told apart.
		int[] producerIds = [.. inputs.Select(input => input.File.RoundId).OfType<int>().Distinct()];
		Dictionary<int, MediaProducer> producers = await context.Rounds.AsNoTracking().Where(round => producerIds.Contains(round.Id)).Select(round => new MediaProducer(round.Id, round.Sequence, round.Kind)).ToDictionaryAsync(round => round.Id, cancellationToken);
		MediaOmittedEvidence? omitted = await context.Rounds.AsNoTracking().Where(round => round.Id == roundId && round.OmittedEvidenceFiles > 0).Select(round => new MediaOmittedEvidence(round.OmittedEvidenceFiles, round.OmittedEvidenceBytes)).FirstOrDefaultAsync(cancellationToken);
		List<(MediaFile File, MediaProducer Producer)> unavailable;
		try
		{
			unavailable = await WriteInputsAsync(project, inputs, producers, omitted, sandbox, cancellationToken);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// This becomes the round's note, which the history shows the challenger. It names no file, not even through a path, whichever file it was: a message that differs for a reviewer's file would tell the challenger that there is one.
			throw new SandboxException("The files for this round could not be written into its sandbox. Check the disk space and the permissions of the project's folder.", exception);
		}

		if (unavailable.Count > 0)
		{
			await MediaStore.RecordUnavailableAsync(context, roundId, [.. unavailable.Select(item => item.File.Id)], cancellationToken);
		}

		if (DescribeUnavailable(unavailable, kind) is string problem)
		{
			using IDisposable held = await _storage.AcquireAsync(cancellationToken);
			await MediaReceipt.WriteAsync(project.Folder, roundId, new MediaCollection([], [problem]), cancellationToken);
		}
	}

	/// <summary>Collects a quiescent output directory. File problems are recorded independently of the round's result. Waiting for other rounds to store their files does not count against the time the collection has; when that runs out, what was stored is kept and a problem says the rest is lost. A damaged receipt, which includes one that does not fit what is in the folder, can never be used, so the collection starts over from the folder, where the published files still are, and a problem says so; the files the receipt listed are reclaimed by <see cref="MediaMaintenance"/>.</summary>
	/// <param name="project">The captured project.</param>
	/// <param name="cardId">The producing card.</param>
	/// <param name="roundId">The producing round.</param>
	/// <param name="outputFolder">The sandbox's host output folder, which must still hold this round's output and no other's.</param>
	/// <param name="commit">The round commit observed by Pyxie, or null.</param>
	/// <param name="cancellationToken">A token to cancel the collection, which the receipt then lets a later one finish.</param>
	/// <returns>Durable files and any collection problems.</returns>
	/// <exception cref="IOException">The receipt could not be read or written now.</exception>
	/// <exception cref="UnauthorizedAccessException">The receipt may not be read or written.</exception>
	public async Task<MediaCollection> CollectAsync(Project project, int cardId, int roundId, string outputFolder, string? commit, CancellationToken cancellationToken)
	{
		using IDisposable held = await _storage.AcquireAsync(cancellationToken);
		using CancellationTokenSource limit = new(s_collectionLimit, _clock);
		using CancellationTokenSource collecting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
		(MediaManifest? manifest, string? manifestProblem) = await ReadManifestAsync(outputFolder, collecting.Token, cancellationToken);
		MediaCollection recovered = await ReadOrReplaceReceiptAsync(project.Folder, cardId, roundId, manifest, cancellationToken);
		if (recovered.Complete)
		{
			return recovered;
		}

		// An earlier try that could not finish no longer matters: this one does, or says so itself.
		List<string> problems = [.. recovered.Problems.Where(problem => problem != MediaProblems.Uncollected)];
		List<MediaFile> files = [.. recovered.Files];
		int? examined = recovered.Examined;
		if (manifest is null)
		{
			if (manifestProblem is null)
			{
				return recovered with { Problems = problems };
			}

			problems.Add(manifestProblem);
		}
		else
		{
			string root = MediaFolder(outputFolder);
			int answered = MediaReceipt.CountExamined(recovered, manifest);
			HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
			try
			{
				for (int index = 0; index < manifest.Files.Count; index++)
				{
					MediaManifestEntry? entry = manifest.Files[index];
					if (index < recovered.Examined)
					{
						if (entry?.Path is not null)
						{
							paths.Add(entry.Path);
						}

						continue;
					}

					collecting.Token.ThrowIfCancellationRequested();

					bool stored = false;
					try
					{
						if (entry is null || entry.Path is null || entry.Path.Length > 512 || !paths.Add(entry.Path) || entry.Caption?.Length > MediaLimits.MaxCaptionLength)
						{
							throw new IOException("A media entry has a duplicate path or invalid metadata.");
						}
						if (!files.Any(file => file.PublicationKey == entry.Path))
						{
							MediaFile file = await StoreAsync(project.Folder, root, entry, files, collecting.Token);
							file.CardId = cardId;
							file.RoundId = roundId;
							file.PublicationKey = entry.Path;
							file.Caption = entry.Caption;
							file.Commit = commit;
							files.Add(file);
							stored = true;
						}
					}
					catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
					{
						problems.Add(DescribeFailure(entry, exception.Message));
					}

					// Counted now that the entry is a file or a problem, and not when the time ran out over it. Going over a receipt of 1.0.0 again, its files can lie ahead, and the count says nothing until the last of them is passed.
					examined = index + 1 < answered ? null : index + 1;
					if (stored)
					{
						await TryWriteProgressAsync(project.Folder, roundId, new MediaCollection(files, problems) { Examined = examined }, collecting.Token);
					}
				}
			}
			catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
			{
				problems.Add(MediaProblems.Uncollected);
			}
		}

		MediaCollection result = new(files, problems, Complete: true) { Examined = examined };
		await MediaReceipt.WriteAsync(project.Folder, roundId, result, cancellationToken);
		return result;
	}

	/// <summary>Notes in the round's receipt that its output could not be collected, keeping what the receipt already has. The note is part of the result even when the receipt cannot be read or written. A receipt that cannot be opened is left as it is, because it may list files that are stored already; a damaged one is replaced, because nobody can read it again.</summary>
	/// <param name="project">The captured project.</param>
	/// <param name="cardId">The producing card.</param>
	/// <param name="roundId">The producing round.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>What the receipt had, with the note added.</returns>
	public async Task<MediaCollection> NoteUncollectedAsync(Project project, int cardId, int roundId, CancellationToken cancellationToken)
	{
		MediaCollection noted = new([], [MediaProblems.Uncollected]);
		try
		{
			using IDisposable held = await _storage.AcquireAsync(cancellationToken);
			MediaCollection receipt = await ReadOrStartOverAsync(project.Folder, cardId, roundId, cancellationToken);
			noted = receipt with { Problems = [.. receipt.Problems.Where(problem => problem != MediaProblems.Uncollected), MediaProblems.Uncollected] };
			await MediaReceipt.WriteAsync(project.Folder, roundId, noted, cancellationToken);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// The storage that failed the collection may fail the receipt too; the caller still has the note.
		}

		return noted;
	}

	/// <summary>Reads the receipt of a round whose end is being recorded, which must go on whatever became of the receipt.</summary>
	/// <param name="projectFolder">The owning project folder.</param>
	/// <param name="cardId">The producing card.</param>
	/// <param name="roundId">The producing round.</param>
	/// <returns>The recorded collection, or only a problem that says files may be lost when the receipt is damaged or cannot be read.</returns>
	public static async Task<MediaCollection> ReadReceiptToRecordAsync(string projectFolder, int cardId, int roundId)
	{
		try
		{
			return await ReadOrStartOverAsync(projectFolder, cardId, roundId, CancellationToken.None);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return new MediaCollection([], [MediaProblems.Uncollected]);
		}
	}

	/// <summary>Reads the receipt of a round an earlier run of Pyxie left open. A damaged one, which includes one that does not fit what the round published, is replaced, so nothing meets it again and its round can still be collected.</summary>
	/// <param name="project">The captured project.</param>
	/// <param name="cardId">The producing card.</param>
	/// <param name="roundId">The producing round.</param>
	/// <param name="outputFolder">The sandbox's host output folder, or null when it does not hold this round's output.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The recorded collection, an empty one when the round has no receipt, or only the problem that files may be missing when the receipt was damaged.</returns>
	/// <exception cref="IOException">The receipt could not be read, or a damaged one not replaced, now.</exception>
	/// <exception cref="UnauthorizedAccessException">The receipt may not be read or replaced.</exception>
	public async Task<MediaCollection> ReadLeftoverReceiptAsync(Project project, int cardId, int roundId, string? outputFolder, CancellationToken cancellationToken)
	{
		using IDisposable held = await _storage.AcquireAsync(cancellationToken);
		MediaManifest? manifest = outputFolder is null ? null : (await ReadManifestAsync(outputFolder, cancellationToken, cancellationToken)).Manifest;

		return await ReadOrReplaceReceiptAsync(project.Folder, cardId, roundId, manifest, cancellationToken);
	}

	private async Task<MediaFile> StoreAsync(string projectFolder, string root, MediaManifestEntry entry, IReadOnlyList<MediaFile> files, CancellationToken cancellationToken)
	{
		await using FileStream content = MediaSource.Open(root, entry.Path);
		ServiceResult<MediaFile> stored = await _storage.WriteAsync(projectFolder, entry.Name, content, _storage.Limits.MaxBatchBytes - files.Sum(file => file.Length), cancellationToken);

		return stored.Value ?? throw new IOException(stored.Error ?? "It could not be stored.");
	}

	private static async Task<MediaCollection> ReadOrStartOverAsync(string projectFolder, int cardId, int roundId, CancellationToken cancellationToken)
	{
		try
		{
			return await MediaReceipt.ReadAsync(projectFolder, cardId, roundId, cancellationToken);
		}
		catch (JsonException)
		{
			return new MediaCollection([], [MediaProblems.Damaged]);
		}
	}

	// Replaced before anything is collected, so the problem survives a collection that is cut off. The caller holds the storage.
	private static async Task<MediaCollection> ReadOrReplaceReceiptAsync(string projectFolder, int cardId, int roundId, MediaManifest? manifest, CancellationToken cancellationToken)
	{
		try
		{
			return await MediaReceipt.ReadAsync(projectFolder, cardId, roundId, manifest, cancellationToken);
		}
		catch (JsonException)
		{
			MediaCollection startedOver = new([], [MediaProblems.Damaged]);
			await MediaReceipt.WriteAsync(projectFolder, roundId, startedOver, cancellationToken);

			return startedOver;
		}
	}

	private static string MediaFolder(string outputFolder) => Path.Combine(outputFolder, "media");

	// What a round published, or a problem for its report when that cannot be read, also because the time for it, which ends the reading, ran out. Both are null when it published nothing.
	private static async Task<(MediaManifest? Manifest, string? Problem)> ReadManifestAsync(string outputFolder, CancellationToken reading, CancellationToken cancellationToken)
	{
		string root = MediaFolder(outputFolder);
		string path = Path.Combine(root, "manifest.json");
		if (!File.Exists(path))
		{
			return (null, null);
		}

		try
		{
			MediaSource.CheckPath(outputFolder);
			MediaSource.CheckPath(root);
			await using FileStream source = MediaSource.OpenRegular(path);
			if (source.Length > MaxManifestBytes)
			{
				throw new IOException("The media manifest exceeds 128 KiB.");
			}

			MediaManifest? manifest = await JsonSerializer.DeserializeAsync<MediaManifest>(source, s_json, reading);
			if (manifest is null || manifest.Version != 1 || manifest.Files is null || manifest.Files.Count > MediaLimits.MaxFiles)
			{
				throw new IOException("The media manifest must use version 1 and contain at most 50 files.");
			}

			return (manifest, null);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
		{
			return (null, MediaProblems.NoManifest(exception.Message));
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			return (null, MediaProblems.Uncollected);
		}
	}

	// Lets a later collection go on from here. The file is stored whether this succeeds or not, so a failure is no problem of the file's: the next write holds it too, and the last one reports a failure.
	private static async Task TryWriteProgressAsync(string projectFolder, int roundId, MediaCollection progress, CancellationToken cancellationToken)
	{
		try
		{
			await MediaReceipt.WriteAsync(projectFolder, roundId, progress, cancellationToken);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
		}
	}

	// Names the file as the agent published it, so a proof that refers to it can be told from one that refers to nothing.
	private static string DescribeFailure(MediaManifestEntry? entry, string reason)
	{
		string name = MediaContent.ValidName(entry?.Name) ? $"'{entry?.Name}'" : "A media file";

		return $"{name} could not be attached: {reason}";
	}

	// Writes the files and their manifest, and gives the files whose stored bytes could not be used. A failure to write is thrown as it is.
	private static async Task<List<(MediaFile File, MediaProducer Producer)>> WriteInputsAsync(Project project, List<RoundMediaInput> inputs, Dictionary<int, MediaProducer> producers, MediaOmittedEvidence? omitted, ISandbox sandbox, CancellationToken cancellationToken)
	{
		string root = Path.Combine(sandbox.InputFolder, "media");
		Directory.CreateDirectory(Path.Combine(root, "files"));
		List<MediaManifestEntry> entries = [];
		List<MediaNotSupplied> notSupplied = [];
		List<(MediaFile File, MediaProducer Producer)> unavailable = [];
		foreach (RoundMediaInput input in inputs)
		{
			MediaFile file = input.File;
			MediaProducer? producer = file.RoundId is int producerId ? producers[producerId] : null;
			string origin = producer is null ? "User context" : $"Agent output from round {producer.Sequence}";
			string relative = $"files/{file.Id:N}";
			if (await TryCopyAsync(file, MediaPaths.Object(project.Folder, file.Id), Path.Combine(root, "files", file.Id.ToString("N")), cancellationToken))
			{
				entries.Add(new MediaManifestEntry { Path = relative, Name = file.Name, Caption = file.Caption, Length = file.Length, Sha256 = file.Sha256, Source = origin });
				continue;
			}

			if (producer is null)
			{
				throw new SandboxException($"The card's media '{file.Name}' is unavailable or changed. Restore it or remove it from the card's context.");
			}

			notSupplied.Add(new MediaNotSupplied(file.Name, file.Caption, origin, MediaNotSupplied.Unavailable));
			unavailable.Add((file, producer));
		}
		await File.WriteAllTextAsync(Path.Combine(root, "manifest.json"), JsonSerializer.Serialize(new MediaInputManifest { Files = entries, NotSupplied = notSupplied, OmittedEvidence = omitted }, s_json), cancellationToken);
		Directory.CreateDirectory(Path.Combine(sandbox.OutputFolder, "media", "files"));

		return unavailable;
	}

	// Reports are quoted in briefings, so the list is kept short; the manifest the round was given has all of it. The challenger is shown the reports of work and resolve rounds and must not learn that the reviewer produced files, so there those are not mentioned at all.
	private static string? DescribeUnavailable(List<(MediaFile File, MediaProducer Producer)> unavailable, RoundKind receiver)
	{
		string[] named = [.. unavailable.Where(item => !(receiver.ChangesWork() && item.Producer.Kind.BelongsToReviewer())).Select(item => $"'{item.File.Name}' from round {item.Producer.Sequence}")];
		if (named.Length == 0)
		{
			return null;
		}

		string more = named.Length > MaxNamedFiles ? $", {named.Length - MaxNamedFiles} more" : string.Empty;

		return MediaProblems.NotSupplied($"{string.Join(", ", named.Take(MaxNamedFiles))}{more}");
	}

	/// <summary>Copies a stored object while checking it against its record, so every byte the agent gets was verified and each file is read once.</summary>
	/// <returns><see langword="false"/> when the stored object cannot be read or is not what was recorded; nothing is left at the destination then.</returns>
	/// <exception cref="IOException">The copy could not be written. That says nothing about the stored object.</exception>
	/// <exception cref="UnauthorizedAccessException">The copy may not be written.</exception>
	private static async Task<bool> TryCopyAsync(MediaFile file, string sourcePath, string destinationPath, CancellationToken cancellationToken)
	{
		FileStream source;
		try
		{
			source = MediaSource.OpenRegular(sourcePath);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return false;
		}

		await using (source)
		{
			return await CopyVerifiedAsync(file, source, destinationPath, cancellationToken);
		}
	}

	// Failing to read the source ends the copy unverified; only failing to write throws.
	private static async Task<bool> CopyVerifiedAsync(MediaFile file, FileStream source, string destinationPath, CancellationToken cancellationToken)
	{
		bool verified = false;
		FileStream destination = new(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0, FileOptions.Asynchronous);
		try
		{
			await using (destination)
			{
				using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
				byte[] buffer = new byte[CopyBufferBytes];
				long copied = 0;
				while (true)
				{
					int read;
					try
					{
						read = await source.ReadAsync(buffer, cancellationToken);
					}
					catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
					{
						return false;
					}
					if (read == 0)
					{
						break;
					}
					copied += read;
					if (copied > file.Length)
					{
						return false;
					}
					hash.AppendData(buffer, 0, read);
					await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
				}
				verified = copied == file.Length && Convert.ToHexString(hash.GetHashAndReset()) == file.Sha256;
			}

			return verified;
		}
		finally
		{
			if (!verified)
			{
				File.Delete(destinationPath);
			}
		}
	}
}
