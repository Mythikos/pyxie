using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pyxie.Data.Transfer.Files.V7;

/// <summary>Generates the settings file's strict version 7 JSON contract.</summary>
[JsonSourceGenerationOptions(WriteIndented = true, IndentSize = 2, NewLine = "\n", UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false, AllowTrailingCommas = false, ReadCommentHandling = JsonCommentHandling.Disallow, PropertyNameCaseInsensitive = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, MaxDepth = 16)]
[JsonSerializable(typeof(SettingsDocumentV7))]
internal sealed partial class SettingsJsonContextV7 : JsonSerializerContext;
