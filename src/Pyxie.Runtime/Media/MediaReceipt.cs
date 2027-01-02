using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

using Pyxie.Data.Entities;
using Pyxie.Data.Media;

namespace Pyxie.Runtime.Media;

/// <summary>Reads and writes the receipt that keeps what came of a round's files until the round's end is recorded. Every reader goes through here, so a receipt either holds only what can be recorded for its round or is refused as damaged.</summary>
/// <remarks>The file holds the receipt and its seal, the SHA-256 of the receipt's bytes as they stand in the file, so reading never depends on writing the same bytes again. A receipt without a seal was written by 1.0.0 or a build soon after it. Nothing vouches for it, so it has to agree with more of what the round published than a sealed one, and with the files that are stored.</remarks>
internal static class MediaReceipt
{
	private const string SealProperty = "seal";
	private const string ContentProperty = "receipt";
	private const string ExaminedProperty = "examined";

	private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

	/// <summary>Reads a round's receipt without consulting the disposable sandbox.</summary>
	/// <param name="projectFolder">The owning project folder.</param>
	/// <param name="cardId">The round's card.</param>
	/// <param name="roundId">The round.</param>
	/// <param name="cancellationToken">A token to cancel reading.</param>
	/// <returns>The recorded collection, or an empty one when the round has no receipt.</returns>
	/// <exception cref="JsonException">The receipt is damaged: it is not one Pyxie writes for this round. It will never be readable.</exception>
	/// <exception cref="IOException">The receipt could not be opened or read now, for example because another program holds it. It may be fine.</exception>
	/// <exception cref="UnauthorizedAccessException">The receipt may not be opened.</exception>
	public static Task<MediaCollection> ReadAsync(string projectFolder, int cardId, int roundId, CancellationToken cancellationToken)
	{
		return ReadAsync(projectFolder, cardId, roundId, published: null, cancellationToken);
	}

	/// <summary>Reads a round's receipt and compares it with what the round published, which shows damage the receipt alone does not.</summary>
	/// <param name="projectFolder">The owning project folder.</param>
	/// <param name="cardId">The round's card.</param>
	/// <param name="roundId">The round.</param>
	/// <param name="published">The manifest of this very round, or null when it published nothing, the manifest cannot be read, or the output folder is no longer the round's. The receipt is then not compared.</param>
	/// <param name="cancellationToken">A token to cancel reading.</param>
	/// <returns>The recorded collection, or an empty one when the round has no receipt.</returns>
	/// <exception cref="JsonException">The receipt is damaged: it is not one Pyxie writes for this round and what it published. It will never be readable.</exception>
	/// <exception cref="IOException">The receipt could not be opened or read now, for example because another program holds it. It may be fine.</exception>
	/// <exception cref="UnauthorizedAccessException">The receipt may not be opened.</exception>
	public static async Task<MediaCollection> ReadAsync(string projectFolder, int cardId, int roundId, MediaManifest? published, CancellationToken cancellationToken)
	{
		string path = MediaPaths.Receipt(projectFolder, roundId);
		if (!File.Exists(path))
		{
			return MediaCollection.Empty;
		}

		await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
		using JsonDocument document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
		bool isSealed;
		MediaCollection? receipt;
		try
		{
			receipt = Parse(document.RootElement, out isSealed);
		}
		catch (InvalidOperationException exception)
		{
			// JSON can escape half a character in a name, which parses but is no text that could be compared.
			throw new JsonException(exception.Message, exception);
		}

		return receipt is not null
			&& IsValid(receipt, cardId, roundId)
			&& HasValidCounts(receipt)
			&& (published is null || BelongsTo(receipt, published, isSealed))
			&& (isSealed || await AreStoredAsync(projectFolder, receipt.Files, cancellationToken))
				? receipt with { IsSealed = isSealed }
				: throw Damaged(roundId);
	}

	/// <summary>Writes a round's receipt in one step, so a reader finds the earlier one or this one. The caller holds the storage.</summary>
	/// <param name="projectFolder">The owning project folder.</param>
	/// <param name="roundId">The round.</param>
	/// <param name="collection">What came of its files so far.</param>
	/// <param name="cancellationToken">A token to cancel writing, which leaves the earlier receipt.</param>
	/// <returns>A task completing once the receipt is on disk.</returns>
	public static async Task WriteAsync(string projectFolder, int roundId, MediaCollection collection, CancellationToken cancellationToken)
	{
		string path = MediaPaths.Receipt(projectFolder, roundId);
		Directory.CreateDirectory(Path.GetDirectoryName(path) ?? throw new InvalidOperationException("A receipt has a parent folder."));
		string temporary = path + ".part";
		byte[] content = JsonSerializer.SerializeToUtf8Bytes(collection, s_json);
		await using (FileStream stream = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
		{
			await using Utf8JsonWriter writer = new(stream);
			writer.WriteStartObject();
			writer.WriteString(SealProperty, Seal(content));
			writer.WritePropertyName(ContentProperty);
			writer.WriteRawValue(content, skipInputValidation: true);
			writer.WriteEndObject();
			await writer.FlushAsync(cancellationToken);
			stream.Flush(flushToDisk: true);
		}
		File.Move(temporary, path, overwrite: true);
	}

	/// <summary>Counts the entries of a round's manifest, from its start, that its receipt answers for. A receipt of 1.0.0 was written each time a file was stored, so it answers for the entries up to its last file.</summary>
	/// <param name="receipt">The round's receipt.</param>
	/// <param name="published">The round's manifest.</param>
	/// <returns>The number of entries.</returns>
	public static int CountExamined(MediaCollection receipt, MediaManifest published)
	{
		if (receipt.Examined is int examined)
		{
			return examined;
		}

		// A path that is listed again was refused there, so a file came from the first entry with its path.
		List<string?> paths = [.. published.Files.Select(entry => entry?.Path)];

		return receipt.Files.Select(file => paths.IndexOf(file.PublicationKey) + 1).DefaultIfEmpty().Max();
	}

	private static string Seal(ReadOnlySpan<byte> content)
	{
		return Convert.ToHexString(SHA256.HashData(content));
	}

	// The receipt in a file, or null when there is none or its seal is not right.
	private static MediaCollection? Parse(JsonElement file, out bool isSealed)
	{
		isSealed = file.ValueKind == JsonValueKind.Object && file.TryGetProperty(SealProperty, out _);
		if (isSealed)
		{
			return Unseal(file)?.Deserialize<MediaCollection>(s_json);
		}

		MediaCollection? receipt = file.Deserialize<MediaCollection>(s_json);

		return receipt is null || file.TryGetProperty(ExaminedProperty, out _) ? receipt : receipt with { Examined = null };
	}

	// The sealed receipt, or null when the seal is not that of the bytes in the file.
	private static JsonElement? Unseal(JsonElement file)
	{
		return file.TryGetProperty(ContentProperty, out JsonElement content) && file.GetProperty(SealProperty) is { ValueKind: JsonValueKind.String } seal && seal.ValueEquals(Seal(JsonMarshal.GetRawUtf8Value(content))) ? content : null;
	}

	private static JsonException Damaged(int roundId)
	{
		return new JsonException($"The receipt of round {roundId} is not one Pyxie writes for it.");
	}

	// Every receipt is written between two entries or at the end, when each examined entry has become a file or a problem. Problems can be more: an entry that 1.0.0 had a problem for can have another one from this build, and some say nothing of an entry.
	private static bool HasValidCounts(MediaCollection receipt)
	{
		return receipt.Files.Count <= MediaLimits.MaxFiles
			&& (receipt.Examined is not int examined || (receipt.Files.Count <= examined && examined <= MediaLimits.MaxFiles && examined <= CountAnswered(receipt)));
	}

	private static int CountAnswered(MediaCollection receipt)
	{
		return receipt.Files.Count + receipt.Problems.Count(MediaProblems.AnswersForEntry);
	}

	// A seal vouches for a complete receipt that leaves entries out, which is what the time limit leaves. Without one the receipt has to answer for every entry.
	private static bool BelongsTo(MediaCollection receipt, MediaManifest published, bool isSealed)
	{
		int examined = CountExamined(receipt, published);
		int answered = CountAnswered(receipt);
		HashSet<string?> paths = new(published.Files.Take(examined).Select(entry => entry?.Path), StringComparer.Ordinal);

		return examined <= published.Files.Count
			&& examined <= answered
			&& receipt.Files.All(file => paths.Contains(file.PublicationKey))
			&& (isSealed || !receipt.Complete || published.Files.Count <= answered);
	}

	// A wrong hash or id would record a file nobody can open, and leave the real one to be removed.
	private static async Task<bool> AreStoredAsync(string projectFolder, IReadOnlyList<MediaFile> files, CancellationToken cancellationToken)
	{
		foreach (MediaFile file in files)
		{
			string path = MediaPaths.Object(projectFolder, file.Id);
			if (!File.Exists(path))
			{
				return false;
			}

			await using FileStream content = MediaSource.OpenRegular(path);
			if (content.Length != file.Length || Convert.ToHexString(await SHA256.HashDataAsync(content, cancellationToken)) != file.Sha256)
			{
				return false;
			}
		}

		return true;
	}

	// JSON can leave out or null what the types say is always there. A file that got through here but not through MediaStore.AddOutputs or the database would keep the round from ever being recorded.
	private static bool IsValid(MediaCollection receipt, int cardId, int roundId)
	{
		return receipt.Files is not null
			&& receipt.Problems is not null
			&& receipt.Problems.All(problem => problem is not null)
			&& receipt.Files.All(file => file is not null && IsValid(file, cardId, roundId))
			&& receipt.Files.DistinctBy(file => file.Id).Count() == receipt.Files.Count
			&& receipt.Files.DistinctBy(file => file.PublicationKey, StringComparer.Ordinal).Count() == receipt.Files.Count;
	}

	private static bool IsValid(MediaFile file, int cardId, int roundId)
	{
		return file.Id != Guid.Empty
			&& file.RoundId == roundId
			&& file.CardId == cardId
			&& file.UploadId is null
			&& !string.IsNullOrWhiteSpace(file.PublicationKey)
			&& !string.IsNullOrWhiteSpace(file.Name)
			&& file.Length is >= 0 and <= MediaLimits.MaxFileBytes
			&& !string.IsNullOrWhiteSpace(file.ContentType)
			&& !string.IsNullOrWhiteSpace(file.Sha256);
	}
}
