namespace Woodpile.Core.Ops;

public sealed record SubmoduleChange(
    string OldSha,
    string NewSha,
    IReadOnlyList<string> Commits);
