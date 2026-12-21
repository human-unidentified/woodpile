namespace Woodpile.Platform.Tools;

public interface IExternalToolLauncher
{
    /// <summary>Starts the program and waits for it to exit. Returns the exit code.</summary>
    Task<int> RunAsync(
        string program,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        CancellationToken cancellationToken = default);
}
