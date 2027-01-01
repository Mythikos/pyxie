using System.Text.Json;

using Pyxie.Data.Enums;
using Pyxie.Data.Services.Pipeline;
using Pyxie.Runtime.Orchestration;

namespace Pyxie.Runtime.Harnesses;

/// <summary>Reads the result file an agent writes at the end of its round (see <see cref="PipelineContract.ResultFile"/>).</summary>
public static class HarnessResultFile
{
	/// <summary>The longest result file Pyxie reads: a note and a report, never this large.</summary>
	public const int MaxLength = 4 * 1024 * 1024;

	/// <summary>Reads the result file's text, as the sandbox handed it over.</summary>
	/// <param name="text">The file's text, read up to one character past <see cref="MaxLength"/>; <see langword="null"/> when the agent wrote none.</param>
	/// <param name="kind">The kind of round, which decides the outcome words.</param>
	/// <returns>The verdict, or why the file is unusable.</returns>
	public static (RoundVerdict? Verdict, string? Problem) Read(string? text, RoundKind kind)
	{
		if (text is null)
		{
			return (null, $"The agent did not write {PipelineContract.ResultFile}.");
		}

		if (text.Length > MaxLength)
		{
			return (null, $"{PipelineContract.ResultFile} is larger than 4 MB.");
		}

		// Some editors and tools start UTF-8 files with a byte order mark, which JSON does not allow.
		return Parse(text.TrimStart('\uFEFF'), kind);
	}

	/// <summary>Checks the text of a result file.</summary>
	/// <param name="text">The file's text.</param>
	/// <param name="kind">The kind of round the agent ran.</param>
	/// <returns>The verdict, or <see langword="null"/> with a reason when the text is not a valid result. A file that has one of <see cref="PipelineContract.ResultFields"/> more than once, whatever the case of the names, is not valid: which of them the agent meant is a guess. A challenger's finding without proof is unproven (see <see cref="PipelineContract.WithProof"/>).</returns>
	public static (RoundVerdict? Verdict, string? Problem) Parse(string text, RoundKind kind)
	{
		string words = string.Join(", ", PipelineContract.OutcomeWords(kind));

		try
		{
			using JsonDocument document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
			JsonElement root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
			{
				return (null, $"{PipelineContract.ResultFile} is not a JSON object.");
			}

			Dictionary<string, JsonElement> fields = new(StringComparer.OrdinalIgnoreCase);
			foreach (JsonProperty property in root.EnumerateObject())
			{
				string? field = PipelineContract.ResultFields.FirstOrDefault(name => string.Equals(name, property.Name, StringComparison.OrdinalIgnoreCase));
				if (field is not null && !fields.TryAdd(field, property.Value))
				{
					return (null, $"{PipelineContract.ResultFile} has \"{field}\" more than once.");
				}
			}

			string? outcome = ReadString(fields, PipelineContract.OutcomeField);
			if (PipelineContract.ResultOf(kind, outcome) is not RoundResult result)
			{
				return (null, $"{PipelineContract.ResultFile} has outcome \"{outcome}\"; a {kind.DisplayName()} round reports one of: {words}.");
			}

			(RoundResult recorded, string? proof) = PipelineContract.WithProof(kind, result, ReadProof(fields));

			return (new RoundVerdict(recorded, ReadString(fields, PipelineContract.NoteField), ReadString(fields, PipelineContract.ReportField)) { Proof = proof }, null);
		}
		catch (JsonException exception)
		{
			return (null, $"{PipelineContract.ResultFile} is not valid JSON: {exception.Message}");
		}
	}

	private static string? ReadString(Dictionary<string, JsonElement> fields, string name)
	{
		return fields.TryGetValue(name, out JsonElement value) ? Text(value) : null;
	}

	// A bare yes or no says whether there is proof, not what it is, so it counts as none. A list or an object is a natural way to give the proof of several findings, so its JSON text is the proof, unless there is nothing in it.
	private static string? ReadProof(Dictionary<string, JsonElement> fields)
	{
		return fields.TryGetValue(PipelineContract.ProofField, out JsonElement value) && value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) && HasContent(value) ? Text(value) : null;
	}

	// Inside a list or an object a yes or no is a value like any other, such as what a call returned.
	private static bool HasContent(JsonElement value)
	{
		return value.ValueKind switch
		{
			JsonValueKind.String => !string.IsNullOrWhiteSpace(value.GetString()),
			JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => true,
			JsonValueKind.Array => value.EnumerateArray().Any(HasContent),
			JsonValueKind.Object => value.EnumerateObject().Any(property => HasContent(property.Value)),
			_ => false,
		};
	}

	private static string? Text(JsonElement value)
	{
		return value.ValueKind switch
		{
			JsonValueKind.String => value.GetString(),
			JsonValueKind.Null or JsonValueKind.Undefined => null,
			_ => value.GetRawText(),
		};
	}
}
