using System.Diagnostics;
using Avalonia;
using Woodpile.Git.Running;
using Woodpile.Platform.Instances;
using Woodpile.Platform.Logging;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;

namespace Woodpile.App;

internal sealed class Program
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
        // Helper starts (rebase editor, askpass questions, status) run while the app window is open.
        if (CliMode.TryRun(args, out var cliExitCode))
        {
            return cliExitCode;
        }

        GitRepositoryVariables.RemoveHookEditorMarkerFromThisProcess();
        var paths = AppPaths.ForCurrentProcess();
        var folderPath = StartupArguments.ReadFolder(args, Environment.CurrentDirectory);
        var shell = new PlatformShell();
        var wait = SingleInstance.WaitForFirstInstanceAsync(
                paths.SettingsPath,
                folderPath,
                SingleInstance.DefaultTimeout,
                shell.AllowSetForegroundWindow)
            .GetAwaiter().GetResult();

        switch (wait.Status)
        {
            case SingleInstanceWaitStatus.Sent:
                return 0;
            case SingleInstanceWaitStatus.NoAnswer:
                return ShowAlreadyRunningMessage(args);
            case SingleInstanceWaitStatus.Unavailable:
                // No lock file can be opened for sharing denial here, so no lock can guard this folder.
                // Start without one as a last resort; another copy could still write the same settings.
                if (wait.Error is { } error)
                {
                    new FileLog(paths.LogsDirectory).Warn(
                        "app",
                        $"Single instance lock unavailable; starting without it. {error}");
                }
                var unlockedApp = new App(null);
                BuildAvaloniaApp(() => unlockedApp).StartWithClassicDesktopLifetime(args);
                return unlockedApp.ExitCode;
            case SingleInstanceWaitStatus.Acquired:
            {
                using var singleInstance = wait.Instance!;
                var app = new App(singleInstance);
                BuildAvaloniaApp(() => app).StartWithClassicDesktopLifetime(args);
                return app.ExitCode;
            }

            default:
                return 1;
        }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => BuildAvaloniaApp(() => new App());

    private static AppBuilder BuildAvaloniaApp(Func<App> createApp)
    {
        var builder = AppBuilder.Configure(createApp)
            .UsePlatformDetect()
            .LogToTrace();
        // WSLg gives X11 a 1x display and Windows upscales it, which blurs the window.
        // Native Wayland receives the real output scale.
        if (OperatingSystem.IsLinux()
            && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WSL_DISTRO_NAME"))
            && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            builder.UseWaylandWithFallback();
        }
        return builder;
    }

    private static int ShowAlreadyRunningMessage(string[] args)
    {
        var app = new App(null, showAlreadyRunningMessage: true);
        BuildAvaloniaApp(() => app).StartWithClassicDesktopLifetime(args);
        return app.ExitCode;
    }
}
