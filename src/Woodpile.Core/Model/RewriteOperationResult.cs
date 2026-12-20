namespace Woodpile.Core.Model;

public sealed record RewriteOperationResult(
    RewriteBackup Backup,
    string HeadSha,
    bool HasConflicts)
{
    public string? AutostashConflictMessage { get; init; }
}
