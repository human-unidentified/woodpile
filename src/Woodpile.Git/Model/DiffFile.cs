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
    bool ChangesMode = false,
    string? OldMode = null,
    string? NewMode = null,
    bool IsTypeChange = false,
    bool IsTooLarge = false)
{
    public bool IsSymbolicLink => OldMode == "120000" || NewMode == "120000";

    public bool HasSameContent(DiffFile other) =>
        OldPath == other.OldPath
        && NewPath == other.NewPath
        && IsBinary == other.IsBinary
        && IsNewFile == other.IsNewFile
        && IsDeletedFile == other.IsDeletedFile
        && IsRenamed == other.IsRenamed
        && OldMode == other.OldMode
        && NewMode == other.NewMode
        && IsTypeChange == other.IsTypeChange
        && IsTooLarge == other.IsTooLarge
        && Hunks.Count == other.Hunks.Count
        && Hunks.Zip(other.Hunks).All(pair =>
            pair.First.Header == pair.Second.Header && pair.First.Lines.SequenceEqual(pair.Second.Lines));
}
