using Xunit;

namespace Pyxie.Tests.Runtime.Media;

/// <summary>Receipts of round 1 of card 1 that Pyxie could not have written, each damaged in its own way.</summary>
internal static class DamagedReceipts
{
	/// <summary>What the round's report says of a damaged receipt.</summary>
	public const string Problem = "Pyxie's record of this round's files was damaged, so some of them may be missing.";

	/// <summary>Gets one receipt for each way the whole of it can be damaged, and two whose file cannot be recorded for the round.</summary>
	public static TheoryData<string> Samples =>
	[
		"{\"files\":[",
		"null",
		"{}",
		"{\"files\":[null],\"problems\":[]}",
		WithFile(roundId: "999"),
		WithFile(cardId: "999"),
	];

	/// <summary>Writes a receipt with one file, valid unless the arguments make it otherwise.</summary>
	/// <returns>The receipt's text.</returns>
	public static string WithFile(string id = "\"7d4f5f0e-58a1-4f6e-9a55-0d7c1f0a2b11\"", string cardId = "1", string roundId = "1", string uploadId = "null", string key = "\"files/a.txt\"", string name = "\"a.txt\"", string length = "1", string contentType = "\"text/plain\"", string sha256 = "\"AB\"")
	{
		return $"{{\"files\":[{File(id, cardId, roundId, uploadId, key, name, length, contentType, sha256)}],\"problems\":[],\"complete\":true,\"examined\":1}}";
	}

	/// <summary>Writes one file of a receipt, valid unless the arguments make it otherwise.</summary>
	/// <returns>The file's text.</returns>
	public static string File(string id = "\"7d4f5f0e-58a1-4f6e-9a55-0d7c1f0a2b11\"", string cardId = "1", string roundId = "1", string uploadId = "null", string key = "\"files/a.txt\"", string name = "\"a.txt\"", string length = "1", string contentType = "\"text/plain\"", string sha256 = "\"AB\"")
	{
		return $"{{\"id\":{id},\"cardId\":{cardId},\"roundId\":{roundId},\"uploadId\":{uploadId},\"publicationKey\":{key},\"name\":{name},\"contentType\":{contentType},\"length\":{length},\"sha256\":{sha256},\"createdUtc\":\"2026-01-01T00:00:00Z\"}}";
	}
}
