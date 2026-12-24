using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;

namespace Woodpile.WindowTests.Fixtures;

/// <summary>Drives the main window with keys and clicks, and waits for the result.</summary>
public sealed class WindowDriver(MainWindow window)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(10);

    public static RawInputModifiers PlatformModifier =>
        OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    public MainWindow Window { get; } = window;

    public MainWindowViewModel ViewModel { get; } = (MainWindowViewModel)window.DataContext!;

    public RepoTabViewModel Tab => ViewModel.ActiveTab ?? throw new InvalidOperationException("No tab is open.");

    public static IReadOnlyList<string> ReadUiErrors()
    {
        var logs = Path.Combine(HeadlessApp.ProfileFolder, "logs");
        return Directory.Exists(logs)
            ? Directory.EnumerateFiles(logs).SelectMany(ReadLogLines).Where(line => line.Contains("| ERROR | ui |", StringComparison.Ordinal)).ToList()
            : [];
    }

    // File.ReadLines fails while the app still has the log open for writing.
    public static IEnumerable<string> ReadLogLines(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    public T Find<T>(string name) where T : Control =>
        Window.FindControl<T>(name) ?? throw new InvalidOperationException($"The window has no {typeof(T).Name} '{name}'.");

    public async Task WaitForStartAsync()
    {
        await WaitForAsync(() => Window.IsActive);
        await WaitForAsync(() => File.Exists(Path.Combine(HeadlessApp.ProfileFolder, "settings.json")));
    }

    /// <summary>Opens the repository in a new tab and waits for its history.</summary>
    public async Task<RepoTabViewModel> OpenAsync(TempRepo repo, int commits)
    {
        // The folder picker of the system has no window here.
        await ViewModel.OpenRepositoryAsync(repo.RepoPath);
        var tab = Tab;
        await WaitForAsync(() => tab.HistoryItems?.Count == commits, () => $"{tab.HistoryItems?.Count} rows, {tab.HistorySummary}");
        return tab;
    }

    public void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None) => Press(Window, key, modifiers);

    public static void Press(Window target, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        target.KeyPressQwerty(key, modifiers);
        // The key can close a dialog.
        if (target.IsVisible)
        {
            target.KeyReleaseQwerty(key, modifiers);
        }
    }

    public static Window WindowOf(Control control) =>
        TopLevel.GetTopLevel(control) as Window ?? throw new InvalidOperationException($"{control} is not in a window.");

    public static Point CenterOf(Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), WindowOf(control))
        ?? throw new InvalidOperationException($"{control} is not in its window.");

    /// <summary>Clicks in the window of the control. It can be another window than the main window.</summary>
    public static void Click(Control control, MouseButton button = MouseButton.Left, int times = 1)
    {
        var target = WindowOf(control);
        var point = CenterOf(control);
        target.MouseMove(point);
        for (var click = 0; click < times; click++)
        {
            target.MouseDown(point, button);
            target.MouseUp(point, button);
        }

        // A row under the pointer has a hover state, and that changes how the list reuses it.
        target.MouseMove(default);
    }

    /// <summary>
    /// Clicks with no run of the UI queue, so no read can end and no dialog can open before the next line of the test.
    /// A mouse click runs the queue. When a dialog opens in it, the next click goes to the main window and takes the
    /// focus from the dialog. The real platforms disable the main window then, but the headless one does not.
    /// </summary>
    public static void ClickAtOnce(Button button)
    {
        Assert.True(button.IsEffectivelyEnabled);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    public async Task<T> WaitForDialogAsync<T>() where T : Window
    {
        await WaitForAsync(() => Window.OwnedWindows.OfType<T>().Any(dialog => dialog.IsActive));
        return Window.OwnedWindows.OfType<T>().Single();
    }

    /// <param name="actual">What the window shows now. The error message has it.</param>
    public async Task WaitForAsync(
        Func<bool> condition,
        Func<string>? actual = null,
        [CallerArgumentExpression(nameof(condition))] string expected = "")
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > Timeout)
            {
                Assert.Fail($"Not true after {Timeout.TotalSeconds:0} s: {expected}. Now: {actual?.Invoke() ?? "no details"}. "
                    + $"Status: '{ViewModel.StatusMessage}'. UI errors: {string.Join(Environment.NewLine, ReadUiErrors())}");
            }

            await Task.Delay(PollInterval);
        }
    }

    public Task WaitForIdleAsync() => WaitForAsync(() => !ViewModel.Tabs.Any(tab => tab.IsBusy));

    /// <summary>Closes the tabs first, so no git command and no file watcher holds a repository.</summary>
    public void Close()
    {
        foreach (var tab in ViewModel.Tabs.ToList())
        {
            ViewModel.CloseTab(tab);
        }

        Window.Close();
    }
}
