namespace Woodpile.Git.Model;

/// <summary>A new or changed regular file in the index.</summary>
/// <param name="OldId">The blob in the compared commit, or null for a new file.</param>
public sealed record StagedFile(string Path, string? OldId, string NewId);
