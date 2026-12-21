using System.Text.Json.Serialization;
using Woodpile.Git.Model;

namespace Woodpile.Git.Ops;

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(WorktreeMetadata))]
internal partial class WorktreeMetadataJsonContext : JsonSerializerContext
{
}
