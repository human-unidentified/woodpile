using System.Runtime.InteropServices;
using System.Text.Json;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App;

public static class CliMode
{
    private const uint AttachParentProcess = 0xFFFFFFFF;

    public static bool TryRun(string[] args, out int exitCode)
    {
        if (args.Length == 0)
        {
            exitCode = 0;
            return false;
        }

        if (string.Equals(args[0], "--seq-edit", StringComparison.Ordinal))
        {
            exitCode = RunSequenceEdit(args);
            return true;
        }

        if (string.Equals(args[0], RebasePlanOps.EditorMode, StringComparison.Ordinal))
        {
            exitCode = RunSequenceReplace(args);
            return true;
        }

        if (string.Equals(args[0], "--msg-edit", StringComparison.Ordinal))
        {
            exitCode = RunMessageEdit(args);
            return true;
        }

        if (!string.Equals(args[0], "status", StringComparison.OrdinalIgnoreCase))
        {
            // Last, because a hook of our git inherits the environment and can start the other modes.
            if (AskPassHelper.IsRequested(args, Environment.GetEnvironmentVariable(AskPass.ModeVariable)))
            {
                exitCode = AskPassHelper.RunAsync(args[0]).GetAwaiter().GetResult();
                return true;
            }

            exitCode = 0;
            return false;
        }

        exitCode = RunStatusAsync(args).GetAwaiter().GetResult();
        return true;
    }

    private static int RunSequenceEdit(string[] args)
    {
        try
        {
            if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
            {
                Console.Error.WriteLine("Usage: Woodpile --seq-edit <todo-file>");
                return 1;
            }

            var planJson = Environment.GetEnvironmentVariable("WOODPILE_REBASE_PLAN");
            if (string.IsNullOrWhiteSpace(planJson))
            {
                Console.Error.WriteLine("WOODPILE_REBASE_PLAN is not set.");
                return 1;
            }

            var plan = RewriteOps.DeserializePlan(planJson);
            if (plan is null || !RewriteOps.ApplySequencePlan(args[1], plan))
            {
                Console.Error.WriteLine("Could not apply the rebase plan to the todo file.");
                return 1;
            }

            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static int RunSequenceReplace(string[] args)
    {
        try
        {
            var planned = Environment.GetEnvironmentVariable(RebasePlanOps.TodoVariable);
            if (args.Length < 2 || string.IsNullOrWhiteSpace(planned))
            {
                Console.Error.WriteLine($"Usage: Woodpile {RebasePlanOps.EditorMode} <todo-file>, with {RebasePlanOps.TodoVariable}");
                return 1;
            }

            if (!RebaseTodoWriter.Replace(args[1], planned))
            {
                Console.Error.WriteLine("The commits of the branch changed. Open the window again.");
                return 1;
            }

            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static int RunMessageEdit(string[] args)
    {
        try
        {
            if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
            {
                Console.Error.WriteLine("Usage: Woodpile --msg-edit <message-file>");
                return 1;
            }

            var source = Environment.GetEnvironmentVariable("WOODPILE_REBASE_MSG_FILE");
            if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
            {
                Console.Error.WriteLine("WOODPILE_REBASE_MSG_FILE is not set or missing.");
                return 1;
            }

            RewriteOps.CopyMessageFile(args[1], source);
            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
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
            if (!GitVersionRequirement.IsSupported(location.Version))
            {
                Console.Error.WriteLine(GitVersionRequirement.TooOldMessage(location.Version, location.ExecutablePath));
                return 1;
            }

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
        catch (GitNotFoundException exception)
        {
            Console.Error.WriteLine(exception.Message);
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
