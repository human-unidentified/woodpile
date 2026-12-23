namespace Woodpile.Git.Model;

public sealed record RefInfo(
    string Name,
    RefKind Kind,
    string TargetSha,
    string? Upstream = null,
    int Ahead = 0,
    int Behind = 0,
    bool IsCurrent = false,
    string? UpstreamRef = null,
    string? UpstreamRemoteRef = null);
