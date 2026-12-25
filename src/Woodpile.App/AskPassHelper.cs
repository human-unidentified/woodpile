using Woodpile.Git.Running;
using Woodpile.Platform.Pipes;
using Woodpile.Platform.Processes;

namespace Woodpile.App;

/// <summary>
/// The mode of Woodpile.exe that git and ssh start with a question. It asks the open window and prints the answer.
/// The environment turns the mode on: SSH_ASKPASS holds only a path, with no arguments.
/// </summary>
internal static class AskPassHelper
{
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Git and ssh give the question as the only argument. A folder or a file is not a question: a hook of our
    /// git inherits the environment and can open the app with it.
    /// </summary>
    public static bool IsRequested(string[] args, string? mode) =>
        args.Length == 1 && !string.IsNullOrEmpty(mode) && !Path.Exists(WithoutTrailingQuote(args[0]));

    // On Windows, "D:\my repo\" arrives as D:\my repo". The quote must not turn an existing
    // folder into a question before StartupArguments can repair it in the desktop start.
    private static string WithoutTrailingQuote(string path) =>
        OperatingSystem.IsWindows() && path.EndsWith('"') ? path[..^1] : path;

    public static async Task<int> RunAsync(string prompt)
    {
        var pipeName = Environment.GetEnvironmentVariable(AskPass.PipeVariable);
        var token = Environment.GetEnvironmentVariable(AskPass.TokenVariable);
        var command = Environment.GetEnvironmentVariable(AskPass.CommandVariable);
        if (Environment.GetEnvironmentVariable(AskPass.ModeVariable) == AskPass.DenyMode
            || Environment.GetEnvironmentVariable("SSH_ASKPASS_PROMPT") == "none"
            || string.IsNullOrEmpty(pipeName)
            || string.IsNullOrEmpty(token)
            || string.IsNullOrEmpty(command))
        {
            return 1;
        }

        using var limit = new CancellationTokenSource(AnswerLimit);
        var answer = await LocalPipeClient.AskAsync(
            pipeName,
            token,
            AskPassServer.Pack(command, Environment.CurrentDirectory, prompt),
            limit.Token).ConfigureAwait(false);
        if (answer is null)
        {
            return 1;
        }

        // Not Console.Out: its encoding depends on the console, and an answer can have any letter.
        var output = Console.OpenStandardOutput();
        await using (output.ConfigureAwait(false))
        {
            await output.WriteAsync(TextEncodings.Utf8NoBom.GetBytes(answer + "\n")).ConfigureAwait(false);
        }

        return 0;
    }
}
