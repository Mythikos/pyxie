using Xunit;

namespace Pyxie.Tests.Runtime.Media;

/// <summary>Receipts of round 1 of card 1 that Pyxie could not have written, each damaged in its own way.</summary>
internal static class DamagedReceipts
{
	/// <summary>What the round's report says of a damaged receipt.</summary>
	public const string Problem = "Pyxie's record of this round's files was damaged, so some of them may be missing.";

	/// <summary>The identity of the file in <see cref="File"/>.</summary>
	public const string FileId = "7d4f5f0e-58a1-4f6e-9a55-0d7c1f0a2b11";

	/// <summary>The content of the file in <see cref="File"/>, which a test stores when the receipt is to have nothing else wrong.</summary>
	public const string FileContent = "a";

	private const string Sha256 = "CA978112CA1BBDCAFAC231B39A23DC4DA786EFF8147C4E72B9807785AFEE48BB";
	private const string Uncollected = "This round's files could not all be collected. Any it published that are not attached to it are lost.";

	/// <summary>Gets one receipt for each way the whole of it can be damaged, four that leave out entries they say were examined, two of them with a line that is about no entry, one with a name that is no text, two whose seal does not fit, two whose file cannot be recorded for the round, and one whose file is not stored.</summary>
	public static TheoryData<string> Samples =>
	[
		"{\"files\":[",
		"null",
		"{}",
		"{\"files\":[null],\"problems\":[]}",
		"{\"files\":[],\"problems\":[],\"examined\":2}",
		"{\"files\":[],\"problems\":[],\"complete\":true,\"examined\":51}",
		"{\"seal\":\"E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855\",\"receipt\":{\"files\":[],\"problems\":[],\"complete\":true,\"examined\":0}}",
		"{\"seal\":null,\"files\":[],\"problems\":[],\"complete\":true,\"examined\":0}",
		$"{{\"files\":[],\"problems\":[\"{Uncollected}\"],\"examined\":1}}",
		"{\"files\":[],\"problems\":[\"Not supplied to this round, because the stored file is missing or changed: 'a.png' from round 2.\"],\"examined\":1}",
		"{\"\\uD800\":1,\"files\":[],\"problems\":[]}",
		WithFile(roundId: "999"),
		WithFile(cardId: "999"),
		WithFile(id: "\"7d4f5f0e-58a1-4f6e-9a55-0d7c1f0a2b13\"", key: "\"files/result.txt\""),
	];

	/// <summary>Writes a receipt with one file, valid unless the arguments make it otherwise.</summary>
	/// <returns>The receipt's text.</returns>
	public static string WithFile(string id = $"\"{FileId}\"", string cardId = "1", string roundId = "1", string uploadId = "null", string key = "\"files/a.txt\"", string name = "\"a.txt\"", string length = "1", string contentType = "\"text/plain\"", string sha256 = $"\"{Sha256}\"", int examined = 1)
	{
		return $"{{\"files\":[{File(id, cardId, roundId, uploadId, key, name, length, contentType, sha256)}],\"problems\":[],\"complete\":true,\"examined\":{examined}}}";
	}

	/// <summary>Writes one file of a receipt, valid unless the arguments make it otherwise.</summary>
	/// <returns>The file's text.</returns>
	public static string File(string id = $"\"{FileId}\"", string cardId = "1", string roundId = "1", string uploadId = "null", string key = "\"files/a.txt\"", string name = "\"a.txt\"", string length = "1", string contentType = "\"text/plain\"", string sha256 = $"\"{Sha256}\"")
	{
		return $"{{\"id\":{id},\"cardId\":{cardId},\"roundId\":{roundId},\"uploadId\":{uploadId},\"publicationKey\":{key},\"name\":{name},\"contentType\":{contentType},\"length\":{length},\"sha256\":{sha256},\"createdUtc\":\"2026-01-01T00:00:00Z\"}}";
	}
}
