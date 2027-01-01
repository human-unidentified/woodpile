using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Threading;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.App.Views;
using Woodpile.Git.Search;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;

namespace Woodpile.WindowTests.Fixtures;

/// <summary>Runs the real app with no screen. Each test gets a new app, a new main window and an empty profile.</summary>
public sealed class HeadlessApp : IDisposable
{
    private readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));

    /// <summary>What the app of this test moved to the bin. The app never gets the bin of the system here.</summary>
    public FakeBin Bin { get; private set; } = new();

    // The session finds this method by its name.
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App.App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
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
    public async Task RunAsync(Func<WindowDriver, Task> test, string? expectedUiError = null, bool preserveProfile = false)
    {
        if (!preserveProfile)
        {
            TestDirectory.Delete(ProfileFolder);
        }
        Bin = new FakeBin();
        // The dispatch task runs continuations on its own thread. Continue on the thread pool, so the test and the
        // session disposal at the end of the collection do not run on that thread and wait for themselves.
        var dispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _session.Dispatch(() => RunApp(test, Bin), CancellationToken.None).ContinueWith(
            task =>
            {
                if (task.IsFaulted)
                {
                    dispatched.TrySetException(task.Exception!.InnerExceptions);
                }
                else if (task.IsCanceled)
                {
                    dispatched.TrySetCanceled();
                }
                else
                {
                    dispatched.TrySetResult();
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        await dispatched.Task;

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

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_platformShell")]
    private static extern ref IPlatformShell ShellOf(MainWindowViewModel viewModel);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_platformShell")]
    private static extern ref IPlatformShell ShellOf(MainWindow window);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_pathIndexCoordinator")]
    private static extern ref PathIndexBuildCoordinator PathIndexOf(MainWindowViewModel viewModel);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_syntax")]
    private static extern ref SyntaxService SyntaxOf(MainWindowViewModel viewModel);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_ui")]
    private static extern ref IUiDispatcher UiOf(MainWindowViewModel viewModel);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "WarnSyntax")]
    private static extern void WarnSyntax(MainWindowViewModel viewModel, string message);

    // The app stops the colors of a file when one line takes 50 ms. A busy machine takes that long for any line.
    private static void RemoveSyntaxTimeLimit(MainWindowViewModel viewModel)
    {
        void Warn(string message) => WarnSyntax(viewModel, message);

        var syntax = new SyntaxService(UiOf(viewModel), HighlightFixture.CreateLoader(Warn), Warn);
        syntax.Use(viewModel.Syntax);
        SyntaxOf(viewModel) = syntax;
    }

    private static void RunApp(Func<WindowDriver, Task> test, FakeBin bin)
    {
        if (Application.Current?.ApplicationLifetime is not ClassicDesktopStyleApplicationLifetime desktop)
        {
            throw new InvalidOperationException("The app has no desktop lifetime.");
        }

        Task? run = null;
        Dispatcher.UIThread.Post(() => run = RunTestAsync(desktop, test, bin));
        using (desktop)
        {
            desktop.Start();
        }

        run!.GetAwaiter().GetResult();
    }

    private static async Task RunTestAsync(ClassicDesktopStyleApplicationLifetime desktop, Func<WindowDriver, Task> test, FakeBin bin)
    {
        try
        {
            var driver = new WindowDriver((MainWindow)desktop.MainWindow!);
            // Each tab takes the shell of the view model when it opens, and no tab is open yet.
            ShellOf(driver.ViewModel) = bin;
            ShellOf(driver.Window) = bin;
            // The app builds the file list below normal priority, so a busy machine can hold it back for a long time.
            PathIndexOf(driver.ViewModel) = new PathIndexBuildCoordinator(priorityClass: ProcessPriorityClass.Normal);
            RemoveSyntaxTimeLimit(driver.ViewModel);
            try
            {
                await driver.WaitForStartAsync();
                await test(driver);
                await driver.WaitForIdleAsync();
            }
            finally
            {
                await driver.CloseAsync();
            }
        }
        finally
        {
            desktop.Shutdown();
        }
    }
}
