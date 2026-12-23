using System.Text.Json;
using System.Text.Json.Serialization;

namespace Woodpile.Git.Model;

public sealed class WorktreeMetadata
{
    public string Agent { get; set; } = string.Empty;

    public string Task { get; set; } = string.Empty;

    public string Note { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public string StatusAt { get; set; } = string.Empty;

    public string CreatedAt { get; set; } = string.Empty;

    /// <summary>Fields of a newer version, so that a write keeps them.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? OtherFields { get; set; }
}
