namespace Woodpile.Git.Model;

public sealed record RefSnapshot(string RawOutput, IReadOnlyList<RefInfo> Refs);
