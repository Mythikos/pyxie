using System.Text.Json;

using Pyxie.Data.Entities;
using Pyxie.Data.Media;

namespace Pyxie.Runtime.Media;

/// <summary>Reads and writes the receipt that keeps what came of a round's files until the round's end is recorded. Every reader goes through here, so a receipt either holds only what can be recorded for its round or is refused as damaged.</summary>
internal static class MediaReceipt
{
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
	public static async Task<MediaCollection> ReadAsync(string projectFolder, int cardId, int roundId, CancellationToken cancellationToken)
	{
		string path = MediaPaths.Receipt(projectFolder, roundId);
		if (!File.Exists(path))
		{
			return MediaCollection.Empty;
		}

		await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
		MediaCollection? receipt = await JsonSerializer.DeserializeAsync<MediaCollection>(stream, s_json, cancellationToken);

		return receipt is not null && IsValid(receipt, cardId, roundId) ? receipt : throw new JsonException($"The receipt of round {roundId} is not one Pyxie writes for it.");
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
		await using (FileStream stream = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
		{
			await JsonSerializer.SerializeAsync(stream, collection, s_json, cancellationToken);
			await stream.FlushAsync(cancellationToken);
			stream.Flush(flushToDisk: true);
		}
		File.Move(temporary, path, overwrite: true);
	}

	// JSON can leave out or null what the types say is always there. A file that got through here but not through MediaStore.AddOutputs or the database would keep the round from ever being recorded.
	private static bool IsValid(MediaCollection receipt, int cardId, int roundId)
	{
		return receipt.Files is not null
			&& receipt.Problems is not null
			&& receipt.Examined >= 0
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
