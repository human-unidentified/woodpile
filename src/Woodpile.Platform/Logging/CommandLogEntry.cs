namespace Woodpile.Platform.Logging;

public sealed record CommandLogEntry(
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    TimeSpan Duration,
    int? ExitCode,
    string? Error,
    string? Tab = null)
{
    /// <summary>The exit code is not zero, but it is a normal answer of the command.</summary>
    public bool IsNormalExit { get; init; }
}
