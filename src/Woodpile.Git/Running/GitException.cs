namespace Woodpile.Git.Running;

public sealed class GitException : Exception
{
    public GitException(
        string executablePath,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        int exitCode,
        string standardError)
        : base(BuildMessage(executablePath, arguments, workingDirectory, exitCode, standardError))
    {
        ExecutablePath = executablePath;
        Arguments = arguments;
        WorkingDirectory = workingDirectory;
        ExitCode = exitCode;
        StandardError = standardError;
    }

    public string ExecutablePath { get; }

    public IReadOnlyList<string> Arguments { get; }

    public string WorkingDirectory { get; }

    public int ExitCode { get; }

    public string StandardError { get; }

    public bool StandardErrorTruncated { get; init; }

    private static string BuildMessage(
        string executablePath,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        int exitCode,
        string standardError)
    {
        var command = string.Join(' ', arguments);
        var error = standardError.Trim();
        return $"git command failed with exit code {exitCode} in '{workingDirectory}': {executablePath} {command}"
            + (error.Length > 0 ? Environment.NewLine + error : string.Empty);
    }
}
