namespace Woodpile.Core.Model;

public sealed record RefSnapshot(string RawOutput, IReadOnlyList<RefInfo> Refs);
