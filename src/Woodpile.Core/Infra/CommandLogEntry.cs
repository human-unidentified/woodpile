namespace Woodpile.Core.Infra;

public sealed record CommandLogEntry(
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    TimeSpan Duration,
    int? ExitCode,
    string? Error,
    string? Tab = null);
