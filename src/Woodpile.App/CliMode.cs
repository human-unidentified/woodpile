using System.Runtime.InteropServices;
using Woodpile.Core.Git;
using Woodpile.Core.Ops;

namespace Woodpile.App;

public static class CliMode
{
    private const uint AttachParentProcess = 0xFFFFFFFF;

    public static bool TryRun(string[] args, out int exitCode)
    {
        if (args.Length == 0 || !string.Equals(args[0], "status", StringComparison.OrdinalIgnoreCase))
        {
            exitCode = 0;
            return false;
        }

        exitCode = RunStatusAsync(args).GetAwaiter().GetResult();
        return true;
    }

    private static async Task<int> RunStatusAsync(string[] args)
    {
        EnsureConsole();
        if (args.Length < 2 || string.IsNullOrWhiteSpace(string.Join(" ", args.Skip(1))))
        {
            Console.Error.WriteLine("Usage: Woodpile status \"<text>\"");
            return 1;
        }

        var status = string.Join(" ", args.Skip(1)).Trim();
        try
        {
            var currentDirectory = Directory.GetCurrentDirectory();
            var location = await new GitLocator().LocateAsync().ConfigureAwait(false);
            var runner = new GitRunner(location.ExecutablePath);
            var topLevel = await runner.RunAsync(
                currentDirectory,
                ["rev-parse", "--show-toplevel"],
                new GitOptions { BackgroundRead = true }).ConfigureAwait(false);
            var worktreePath = topLevel.StandardOutput.Trim();
            if (string.IsNullOrEmpty(worktreePath))
            {
                Console.Error.WriteLine("Not inside a Git worktree.");
                return 1;
            }

            await new WorktreeOps(runner).UpdateStatusAsync(worktreePath, status).ConfigureAwait(false);
            return 0;
        }
        catch (GitException exception)
        {
            var error = exception.StandardError.Trim();
            Console.Error.WriteLine(error.Length > 0 ? error : exception.Message);
            return 1;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static void EnsureConsole()
    {
        if (!OperatingSystem.IsWindows() || Console.IsErrorRedirected || Console.IsOutputRedirected)
        {
            return;
        }

        try
        {
            AttachConsole(AttachParentProcess);
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint dwProcessId);
}
