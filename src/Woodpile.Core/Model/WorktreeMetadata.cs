namespace Woodpile.Core.Model;

public sealed class WorktreeMetadata
{
    public string Agent { get; set; } = string.Empty;

    public string Task { get; set; } = string.Empty;

    public string Note { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public string StatusAt { get; set; } = string.Empty;

    public string CreatedAt { get; set; } = string.Empty;
}
