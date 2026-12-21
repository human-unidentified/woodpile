namespace Woodpile.Git.Running;

public sealed record GitResult(string StandardOutput, string StandardError, int ExitCode);
