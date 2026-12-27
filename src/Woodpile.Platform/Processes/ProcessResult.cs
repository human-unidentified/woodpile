namespace Woodpile.Platform.Processes;

public sealed record ProcessResult(string StandardOutput, string StandardError, int ExitCode, TimeSpan Duration)
{
    public bool StandardErrorTruncated { get; init; }
}
