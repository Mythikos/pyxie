using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pyxie.Data.Transfer.Files.V5;

/// <summary>Generates the settings file's strict version five JSON contract.</summary>
[JsonSourceGenerationOptions(WriteIndented = true, IndentSize = 2, NewLine = "\n", UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false, AllowTrailingCommas = false, ReadCommentHandling = JsonCommentHandling.Disallow, PropertyNameCaseInsensitive = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, MaxDepth = 16)]
[JsonSerializable(typeof(SettingsDocumentV5))]
internal sealed partial class SettingsJsonContextV5 : JsonSerializerContext;
