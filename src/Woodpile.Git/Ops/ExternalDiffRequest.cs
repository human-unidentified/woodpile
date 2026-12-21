namespace Woodpile.Git.Ops;

public sealed record ExternalDiffRequest(
    string Path,
    string? OldPath,
    ExternalDiffSource Source,
    string? FromRevision = null,
    string? ToRevision = null)
{
    public static ExternalDiffRequest Working(string path, string? oldPath, bool staged) =>
        new(path, oldPath, staged ? ExternalDiffSource.Staged : ExternalDiffSource.Unstaged);

    public static ExternalDiffRequest Commit(string path, string? oldPath, string sha) =>
        new(path, oldPath, ExternalDiffSource.Revisions, sha + "^", sha);

    public static ExternalDiffRequest Comparison(string path, string? oldPath, string fromSha, string toSha) =>
        new(path, oldPath, ExternalDiffSource.Revisions, fromSha, toSha);
}
