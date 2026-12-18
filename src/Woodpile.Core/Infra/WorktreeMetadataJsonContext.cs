using System.Text.Json.Serialization;
using Woodpile.Core.Model;

namespace Woodpile.Core.Infra;

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(WorktreeMetadata))]
internal partial class WorktreeMetadataJsonContext : JsonSerializerContext
{
}
