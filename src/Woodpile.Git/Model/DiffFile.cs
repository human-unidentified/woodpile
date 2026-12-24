namespace Woodpile.Git.Model;

public sealed record DiffFile(
    string OldPath,
    string NewPath,
    bool IsBinary,
    bool IsNewFile,
    bool IsDeletedFile,
    bool IsRenamed,
    IReadOnlyList<DiffHunk> Hunks,
    bool HasDecodingErrors = false,
    string? OldBlobId = null,
    string? NewBlobId = null,
    bool IgnoresWhitespace = false,
    bool ChangesMode = false)
{
    public bool HasSameContent(DiffFile other) =>
        OldPath == other.OldPath
        && NewPath == other.NewPath
        && IsBinary == other.IsBinary
        && IsNewFile == other.IsNewFile
        && IsDeletedFile == other.IsDeletedFile
        && IsRenamed == other.IsRenamed
        && Hunks.Count == other.Hunks.Count
        && Hunks.Zip(other.Hunks).All(pair =>
            pair.First.Header == pair.Second.Header && pair.First.Lines.SequenceEqual(pair.Second.Lines));
}
