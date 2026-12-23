using System.Diagnostics;
using Woodpile.Git.Running;

namespace Woodpile.App;

/// <summary>Starts Woodpile again and tells the new process why.</summary>
internal static class AppRestart
{
    private const string RestartedArgument = "--restarted";
    private const string WithoutTabsArgument = "--without-tabs";

    public static StartMode ReadMode(IReadOnlyList<string> args) => args switch
    {
        [RestartedArgument] => StartMode.Restarted,
        [WithoutTabsArgument] => StartMode.WithoutTabs,
        _ => StartMode.Normal,
    };

    public static ProcessStartInfo CreateStartInfo(string executablePath, StartMode mode)
    {
        var start = new ProcessStartInfo(executablePath) { UseShellExecute = false };
        start.ArgumentList.Add(mode == StartMode.WithoutTabs ? WithoutTabsArgument : RestartedArgument);
        // A Woodpile that a git hook started has this variable. With it, one argument is a question of git.
        start.Environment.Remove(AskPass.ModeVariable);
        return start;
    }

    public static void Start(StartMode mode)
    {
        if (Environment.ProcessPath is { } executablePath)
        {
            using var process = Process.Start(CreateStartInfo(executablePath, mode));
        }
    }
}
