using Woodpile.Platform.Text;

namespace Woodpile.Git.Model;

/// <summary>A hidden commit with the unsaved work of a working copy.</summary>
/// <param name="FileCount">The files that differed from HEAD.</param>
/// <param name="SkippedFiles">Files that are not in the snapshot, because they are too large or git could not read them.</param>
public sealed record WorktreeSnapshot(
    string RefName,
    string Sha,
    string TreeSha,
    DateTimeOffset CreatedAt,
    string Branch,
    SnapshotKind Kind,
    int FileCount,
    IReadOnlyList<string> SkippedFiles)
{
    public string ShortSha => ShaText.ShortSha(Sha);
}
