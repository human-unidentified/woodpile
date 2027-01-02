using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Win32.SafeHandles;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;

namespace Woodpile.WindowTests.Fixtures;

/// <summary>Drives the main window with keys and clicks, and waits for the result.</summary>
public sealed class WindowDriver(MainWindow window)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(2);
    private const int RecentGitCommandCount = 10;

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

    public static IReadOnlyList<string> ReadRecentGitCommands()
    {
        var logs = Path.Combine(HeadlessApp.ProfileFolder, "logs");
        return Directory.Exists(logs)
            ? Directory.EnumerateFiles(logs)
                .OrderBy(path => path, StringComparer.Ordinal)
                .SelectMany(ReadLogLines)
                .Where(IsGitCommandLogLine)
                .TakeLast(RecentGitCommandCount)
                .ToList()
            : [];
    }

    private static bool IsGitCommandLogLine(string line)
    {
        var parts = line.Split(" | ", 4);
        return parts.Length == 4 && parts[3].StartsWith("git ", StringComparison.Ordinal);
    }

    public static IEnumerable<string> ReadLogLines(string path)
    {
        using var reader = new StreamReader(OpenLog(path));
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    // The app writes the log while a test reads it. On Unix it then holds an exclusive lock, and each read of .NET
    // asks for a lock too, also with FileShare.ReadWrite. A file that libc opens has none.
    private static FileStream OpenLog(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }

        const int readOnly = 0;
        var handle = OpenWithNoLock(path, readOnly);
        return handle.IsInvalid
            ? throw new IOException($"Cannot open '{path}', error {Marshal.GetLastPInvokeError()}.")
            : new FileStream(handle, FileAccess.Read);
    }

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern SafeFileHandle OpenWithNoLock(string path, int flags);

    public T Find<T>(string name) where T : Control =>
        Window.FindControl<T>(name)
        // A view inside the window has its own name scope.
        ?? Window.GetLogicalDescendants().OfType<T>().FirstOrDefault(control => control.Name == name)
        ?? throw new InvalidOperationException($"The window has no {typeof(T).Name} '{name}'.");

    public async Task WaitForStartAsync()
    {
        await WaitForAsync(() => Window.IsActive);
        await WaitForAsync(() => File.Exists(Path.Combine(HeadlessApp.ProfileFolder, "settings.json")));
    }

    /// <summary>Opens the repository in a new tab and waits for the end of its first load.</summary>
    public async Task<RepoTabViewModel> OpenAsync(TempRepo repo, int commits)
    {
        // The folder picker of the system has no window here.
        await ViewModel.OpenRepositoryAsync(repo.RepoPath);
        var tab = Tab;
        // The status bar must be the same on a slow and on a fast machine.
        tab.Health.HealthSuggestionDismissed = true;
        await WaitForAsync(
            () => tab.FirstLoad.IsCompleted && tab.HistoryItems?.Count == commits && (commits == 0 || tab.CommitDetails.SelectedCommit is not null),
            () => $"{tab.HistoryItems?.Count} rows, {tab.HistorySummary}, first load {tab.FirstLoad.Status}");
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
    public static void Click(Control control, MouseButton button = MouseButton.Left, int times = 1) =>
        ClickAt(control, () => CenterOf(control), button, times);

    /// <summary>
    /// Clicks at a point of the control. The point is computed again after the mouse moves, and the control must be
    /// under it then; otherwise the test fails here instead of missing the click and timing out later.
    /// </summary>
    public static void ClickAt(Control control, Func<Point> pointOf, MouseButton button = MouseButton.Left, int times = 1)
    {
        var target = WindowOf(control);
        target.MouseMove(pointOf());
        var point = pointOf();
        var hit = target.InputHitTest(point);
        if (!IsUnder(control, hit))
        {
            Assert.Fail(
                $"Expected click target {Describe(control)} at {point} in {Describe(target)}, "
                + $"but under the point is {Describe(hit)}.");
        }

        for (var click = 0; click < times; click++)
        {
            target.MouseDown(point, button);
            target.MouseUp(point, button);
        }

        // A row under the pointer has a hover state, and that changes how the list reuses it.
        target.MouseMove(default);
    }

    /// <summary>Presses the left button on the control, moves to the point and releases the button there.</summary>
    public static void Drag(Control from, Func<Point> to)
    {
        var target = WindowOf(from);
        Press(from, MouseButton.Left);
        target.MouseMove(to(), RawInputModifiers.LeftMouseButton);
        target.MouseUp(to(), MouseButton.Left);
    }

    public static void Press(Control control, MouseButton button)
    {
        var target = WindowOf(control);
        target.MouseMove(CenterOf(control));
        target.MouseDown(CenterOf(control), button);
    }

    private static bool IsUnder(Control control, IInputElement? hit)
    {
        for (var visual = hit as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (ReferenceEquals(visual, control))
            {
                return true;
            }
        }

        return false;
    }

    internal static string Describe(IInputElement? element)
    {
        if (element is null)
        {
            return "nothing";
        }

        var text = element.GetType().Name;
        if (element is not Control control)
        {
            return text;
        }

        if (!string.IsNullOrEmpty(control.Name))
        {
            text += $" '{control.Name}'";
        }

        var automationName = AutomationProperties.GetName(control);
        if (!string.IsNullOrEmpty(automationName) && automationName != control.Name)
        {
            text += $" ({Shorten(automationName)})";
        }

        if (control is TextBlock { Text: { Length: > 0 } content })
        {
            text += $" \"{Shorten(content)}\"";
        }

        text += DescribeContext(control.DataContext);
        return text;
    }

    private static string DescribeContext(object? context) => context switch
    {
        null => string.Empty,
        HistoryRow row => $" [{row.ShortSha} {Shorten(row.Subject)}]",
        _ => context.ToString() is { Length: > 0 } text && text != context.GetType().FullName
            ? $" [{Shorten(text)}]"
            : string.Empty,
    };

    private static string Shorten(string text) => text.Length <= 80 ? text : text[..80] + "...";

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
                    + $"Status: '{ViewModel.StatusMessage}'. UI errors: {string.Join(Environment.NewLine, ReadUiErrors())}."
                    + $"{Environment.NewLine}{Diagnostics()}");
            }

            await Task.Delay(PollInterval);
        }
    }

    /// <summary>Collects garbage until nothing holds the references.</summary>
    public Task WaitForReleaseAsync(IReadOnlyList<WeakReference> references)
    {
        var rounds = 0;
        return WaitForAsync(
            () =>
            {
                rounds++;
                // The collection takes longer than the poll interval, so the poll alone starves jobs of a lower
                // priority. The end of a cancelled read is such a job, and it holds the data of the closed view.
                Dispatcher.UIThread.RunJobs();
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }

                return references.All(reference => !reference.IsAlive);
            },
            () => $"{DescribeAlive(references)} after {rounds} rounds",
            "every reference is released");
    }

    private static string DescribeAlive(IReadOnlyList<WeakReference> references)
    {
        var alive = references
            .Select((reference, index) => (reference.Target, Index: index))
            .Where(item => item.Target is not null)
            .Select(item => $"[{item.Index}] {item.Target!.GetType().Name}")
            .ToList();
        return $"Still alive: {alive.Count} of {references.Count}: {string.Join(", ", alive)}";
    }

    internal string Diagnostics()
    {
        var activeWindow = Window.OwnedWindows.FirstOrDefault(owned => owned.IsActive) ?? Window;
        var focused = Describe(activeWindow.FocusManager?.GetFocusedElement());
        var selectedCommit = ViewModel.ActiveTab switch
        {
            null => "no tab",
            { CommitDetails.SelectedCommit: { } commit } => $"{commit.Sha} '{commit.Subject}'",
            _ => "none",
        };
        var commands = ReadRecentGitCommands();
        var commandText = commands.Count == 0
            ? "  none"
            : string.Join(Environment.NewLine, commands.Select(command => $"  {command}"));
        return $"Focused: {focused}. Selected commit: {selectedCommit}. "
            + $"Recent git commands:{Environment.NewLine}{commandText}";
    }

    public Task WaitForIdleAsync() => WaitForAsync(() => !ViewModel.Tabs.Any(tab => tab.IsBusy));

    /// <summary>Closes the tabs first, so no git command and no file watcher holds a repository.</summary>
    public async Task CloseAsync()
    {
        foreach (var tab in ViewModel.Tabs.ToList())
        {
            ViewModel.CloseTab(tab);
        }

        if (!Window.IsVisible)
        {
            return;
        }

        await CloseMainWindowAsync();
    }

    public async Task CloseMainWindowAsync()
    {
        foreach (var ownedDialog in Window.OwnedWindows.OfType<DialogBase>().ToList())
        {
            ownedDialog.Close();
        }

        if (Window.OwnedWindows.OfType<DialogBase>().Any())
        {
            await WaitForAsync(() => !Window.OwnedWindows.OfType<DialogBase>().Any(),
                () => $"Owned dialogs still open: {Window.OwnedWindows.Count}");
        }

        Window.Close();
        ConfirmDialog? dialog = null;
        await WaitForAsync(
            () => !Window.IsVisible || (dialog = Window.OwnedWindows.OfType<ConfirmDialog>().FirstOrDefault()) is not null,
            () => $"Window visible: {Window.IsVisible}, owned dialogs: {Window.OwnedWindows.Count}");
        if (Window.IsVisible)
        {
            await ConfirmDialogAsync(dialog!);
        }

        await WaitForAsync(() => !Window.IsVisible, () => $"Window still visible; owned dialogs: {Window.OwnedWindows.Count}");
    }

    public async Task ConfirmCloseAsync(Window owner)
    {
        ConfirmDialog? dialog = null;
        await WaitForAsync(() => (dialog = owner.OwnedWindows.OfType<ConfirmDialog>().FirstOrDefault()) is not null);
        await ConfirmDialogAsync(dialog!);
    }

    private async Task ConfirmDialogAsync(ConfirmDialog dialog)
    {
        dialog.GetVisualDescendants().OfType<Button>()
            .Single(button => button.Content is string text && text != "Cancel")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForAsync(() => !dialog.IsVisible);
    }
}
