using System;
using System.Diagnostics;
using Avalonia;
using Woodpile.Git.Running;

namespace Woodpile.App;

sealed class Program
{
    internal static Stopwatch StartupWatch { get; private set; } = new();

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static int Main(string[] args)
    {
        StartupWatch = Stopwatch.StartNew();
        GitRepositoryVariables.RemoveFromThisProcess();
        if (CliMode.TryRun(args, out var cliExitCode))
        {
            return cliExitCode;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
