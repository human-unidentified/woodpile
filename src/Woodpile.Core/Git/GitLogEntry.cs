namespace Woodpile.Core.Git;

public sealed record GitLogEntry(
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    TimeSpan Duration,
    int? ExitCode,
    string? Error,
    string? Tab = null);
