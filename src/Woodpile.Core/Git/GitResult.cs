namespace Woodpile.Core.Git;

public sealed record GitResult(string StandardOutput, string StandardError, int ExitCode);
