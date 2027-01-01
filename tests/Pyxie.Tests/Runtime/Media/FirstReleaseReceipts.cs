namespace Pyxie.Tests.Runtime.Media;

/// <summary>Receipts as 1.0.0 wrote them, with no seal and no count of the entries examined. Only the paths in the problems are made up. The round published, in this order, a file that is gone, one it stored, the same path again, and a second file it stored.</summary>
internal static class FirstReleaseReceipts
{
	/// <summary>The manifest of the round.</summary>
	public const string Manifest = """{"version":1,"files":[{"path":"files/gone.txt","name":"gone.txt"},{"path":"files/first.txt","name":"first.txt","caption":"The \"first\" <one>"},{"path":"files/first.txt","name":"again.txt"},{"path":"files/second.txt","name":"second.txt"}]}""";

	/// <summary>What 1.0.0 says of the file that is gone.</summary>
	public const string GoneProblem = "A media file could not be attached: Could not find file '/pyxie/out/media/files/gone.txt'.";

	/// <summary>What 1.0.0 says of the path that is listed twice.</summary>
	public const string DuplicateProblem = "A media file could not be attached: A media entry has a duplicate path or invalid metadata.";

	/// <summary>The receipt of round 1 when 1.0.0 stopped while it stored the second file.</summary>
	public const string Open = """
		{
		  "files": [
		    {
		      "id": "f0a784ca-8203-44de-b65d-d5acf7aa5de7",
		      "cardId": 1,
		      "uploadId": null,
		      "roundId": 1,
		      "publicationKey": "files/first.txt",
		      "name": "first.txt",
		      "contentType": "application/octet-stream",
		      "length": 5,
		      "sha256": "A7937B64B8CAA58F03721BB6BACF5C78CB235FEBE0E70B1B84CD99541461A08E",
		      "caption": "The \u0022first\u0022 \u003Cone\u003E",
		      "commit": "0123abc",
		      "createdUtc": "2026-11-20T09:30:01.2345678Z",
		      "removedUtc": null
		    }
		  ],
		  "problems": [
		    "A media file could not be attached: Could not find file \u0027/pyxie/out/media/files/gone.txt\u0027."
		  ],
		  "complete": false
		}
		""";

	/// <summary>The receipt of round 1 when 1.0.0 stopped after it had collected everything and before it recorded the round.</summary>
	public const string Complete = """
		{
		  "files": [
		    {
		      "id": "f0a784ca-8203-44de-b65d-d5acf7aa5de7",
		      "cardId": 1,
		      "uploadId": null,
		      "roundId": 1,
		      "publicationKey": "files/first.txt",
		      "name": "first.txt",
		      "contentType": "application/octet-stream",
		      "length": 5,
		      "sha256": "A7937B64B8CAA58F03721BB6BACF5C78CB235FEBE0E70B1B84CD99541461A08E",
		      "caption": "The \u0022first\u0022 \u003Cone\u003E",
		      "commit": null,
		      "createdUtc": "2026-11-20T09:30:01.2345678Z",
		      "removedUtc": null
		    },
		    {
		      "id": "d4d9e9aa-b2d7-41af-8ffe-2689abc31551",
		      "cardId": 1,
		      "uploadId": null,
		      "roundId": 1,
		      "publicationKey": "files/second.txt",
		      "name": "second.txt",
		      "contentType": "application/octet-stream",
		      "length": 6,
		      "sha256": "16367AACB67A4A017C8DA8AB95682CCB390863780F7114DDA0A0E0C55644C7C4",
		      "caption": null,
		      "commit": null,
		      "createdUtc": "2026-11-20T09:30:01.2345678Z",
		      "removedUtc": null
		    }
		  ],
		  "problems": [
		    "A media file could not be attached: Could not find file \u0027/pyxie/out/media/files/gone.txt\u0027.",
		    "A media file could not be attached: A media entry has a duplicate path or invalid metadata."
		  ],
		  "complete": true
		}
		""";
}
