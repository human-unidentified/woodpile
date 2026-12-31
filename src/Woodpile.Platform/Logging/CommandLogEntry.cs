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
    /// <summary>No zero exit code, but no error: a normal answer of the command, or a cancel.</summary>
    public bool IsNormalExit { get; init; }
}
