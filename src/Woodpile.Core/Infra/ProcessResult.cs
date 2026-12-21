namespace Woodpile.Core.Infra;

public sealed record ProcessResult(string StandardOutput, string StandardError, int ExitCode, TimeSpan Duration);
