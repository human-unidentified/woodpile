using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Threading;
using Woodpile.App.Views;
using Woodpile.Platform.Storage;
using Woodpile.Tests.Fixtures;

namespace Woodpile.WindowTests.Fixtures;

/// <summary>Runs the real app with no screen. Each test gets a new app, a new main window and an empty profile.</summary>
public sealed class HeadlessApp : IDisposable
{
    private readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));

    // The session finds this method by its name.
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App.App>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions())
        .AfterPlatformServicesSetup(builder => LifetimeOf(builder) = new ClassicDesktopStyleApplicationLifetime
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown,
        });

    /// <summary>The folder with the settings, the logs and the cache of the app under test.</summary>
    public static string ProfileFolder
    {
        get
        {
            var paths = AppPaths.ForCurrentProcess();
            Assert.True(paths.IsPortable, "portable.flag is missing. The app would use the profile of the user.");
            return Path.GetDirectoryName(paths.SettingsPath)!;
        }
    }

    /// <param name="expectedUiError">A part of the one UI error that the test causes on purpose.</param>
    public async Task RunAsync(Func<WindowDriver, Task> test, string? expectedUiError = null)
    {
        TestDirectory.Delete(ProfileFolder);
        await _session.Dispatch(() => RunApp(test), CancellationToken.None);
        var errors = WindowDriver.ReadUiErrors();
        if (expectedUiError is null)
        {
            Assert.Empty(errors);
        }
        else
        {
            Assert.Contains(expectedUiError, Assert.Single(errors));
        }
    }

    public void Dispose()
    {
        _session.Dispose();
        TestDirectory.Delete(ProfileFolder);
    }

    // The session starts the app with no lifetime, and it has no option for one. Without a desktop lifetime the app
    // opens no window, and AppFocus sees no active window.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_lifetime")]
    private static extern ref IApplicationLifetime? LifetimeOf(AppBuilder builder);

    private static void RunApp(Func<WindowDriver, Task> test)
    {
        if (Application.Current?.ApplicationLifetime is not ClassicDesktopStyleApplicationLifetime desktop)
        {
            throw new InvalidOperationException("The app has no desktop lifetime.");
        }

        Task? run = null;
        Dispatcher.UIThread.Post(() => run = RunTestAsync(desktop, test));
        using (desktop)
        {
            desktop.Start();
        }

        run!.GetAwaiter().GetResult();
    }

    private static async Task RunTestAsync(ClassicDesktopStyleApplicationLifetime desktop, Func<WindowDriver, Task> test)
    {
        try
        {
            var driver = new WindowDriver((MainWindow)desktop.MainWindow!);
            try
            {
                await driver.WaitForStartAsync();
                await test(driver);
                await driver.WaitForIdleAsync();
            }
            finally
            {
                driver.Close();
            }
        }
        finally
        {
            desktop.Shutdown();
        }
    }
}
