using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Storage;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RepoBrowserHistoryLifetimeTests(HeadlessApp app)
{
    [Fact]
    public async Task OpenAndClose20BrowserWindows_WithHistoryDiffColorsBlamePinAndReturn_ReleasesThem()
    {
        using var repo = new TempRepo();
        var fixture = CreateLifetimeRepo(repo);
        await app.RunAsync(async driver =>
        {
            _ = await driver.OpenAsync(repo, commits: fixture.CommitCount);
            var references = new List<WeakReference>();
            for (var i = 0; i < 20; i++)
            {
                references.AddRange(await RunHistoryCycleAsync(driver, fixture.SideSha, returnToHistory: i % 2 == 0));
            }

            await driver.WaitForAsync(
                () =>
                {
                    for (var attempt = 0; attempt < 3; attempt++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    return references.All(reference => !reference.IsAlive);
                },
                () => $"Still alive: {references.Count(reference => reference.IsAlive)} of {references.Count}");
        });
    }

    [Fact]
    public async Task CloseDuringHistoryReading_IgnoresLateDataAndRepeatedDisposeIsSafe()
    {
        using var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "false");
        repo.WriteFile("code.cs", "// sample\npublic sealed class Sample { public int Value = 1; }\n");
        repo.Commit("Base");
        var baseSha = Head(repo);
        repo.WriteFile("code.cs", "// sample\npublic sealed class Sample { public int Value = 2; }\n");
        repo.Commit("Edit");
        var headSha = Head(repo);

        await app.RunAsync(async driver =>
        {
            var references = new List<WeakReference>();
            for (var i = 0; i < 5; i++)
            {
                references.AddRange(await RunCloseDuringReadingCycleAsync(driver, repo, headSha, baseSha));
            }

            await driver.WaitForAsync(
                () =>
                {
                    for (var attempt = 0; attempt < 3; attempt++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }

                    return references.All(reference => !reference.IsAlive);
                },
                () => $"Still alive: {references.Count(reference => reference.IsAlive)} of {references.Count}");
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference[]> RunHistoryCycleAsync(WindowDriver driver, string sideSha, bool returnToHistory)
    {
        var (browser, model) = await OpenBrowserOnActiveTabAsync(driver);
        await ClickTreeRowAsync(driver, browser, model, "code.cs");
        model.HistoryFirstParent = true;
        WindowDriver.Press(browser, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
        await driver.WaitForAsync(() =>
            model.DetailMode == BrowserDetailMode.History
            && model.History is
            {
                HasReachedEnd: true,
                IsLoading: false,
                SelectedEntries.Count: 1,
                DiffLines.Count: > 0,
            } history
            && history.Entries.Count == 4
            && history.Entries.All(entry => entry.Sha != sideSha)
            && !history.IsDiffOutdated);
        var firstHistory = model.History!;
        var historyView = browser.FindControl<RepoHistoryView>("HistoryView")!;
        var diffPane = historyView.GetVisualDescendants().OfType<DiffPane>().Single();
        var diffView = diffPane.GetVisualDescendants().OfType<DiffViewControl>().Single();
        await driver.WaitForAsync(() => diffView.IsEffectivelyVisible && diffView.ColoredTextCount > 0,
            () => $"{diffView.ColoredTextCount} colored history lines");

        await firstHistory.SetSelectionAsync([firstHistory.Entries[0], firstHistory.Entries[^1]]);
        await driver.WaitForAsync(() =>
            firstHistory.SelectedEntries.Count == 2
            && firstHistory.DiffHeader.StartsWith("Compare code.cs (file): ", StringComparison.Ordinal)
            && firstHistory.DiffLines is { Count: > 0 }
            && !firstHistory.IsDiffOutdated);
        await driver.WaitForAsync(() => diffView.ColoredTextCount > 0);
        var compareLines = Assert.IsType<SyntaxDiffLines>(firstHistory.DiffLines);
        var selectedEntries = firstHistory.SelectedEntries.ToArray();

        WindowDriver.Press(browser, PhysicalKey.Digit3, WindowDriver.PlatformModifier);
        var blameHost = browser.FindControl<BlameView>("BlameHost")!;
        var blameControl = blameHost.FindControl<BlameViewControl>("BlameControl")!;
        await driver.WaitForAsync(() =>
            model.DetailMode == BrowserDetailMode.Blame
            && model.Blame is { State: BlameState.Ready, Lines.Count: 6, Model: not null } blame
            && blameControl.IsFocused);
        var blameModel = model.Blame!;
        var sideLine = -1;
        for (var line = 0; line < blameModel.Lines!.Count; line++)
        {
            if (blameModel.Lines[line].Contains("Side =", StringComparison.Ordinal))
            {
                sideLine = line;
                break;
            }
        }

        Assert.True(sideLine >= 0);
        blameModel.GoToLine(sideLine + 1);
        await driver.WaitForAsync(() => blameModel.CurrentLine == sideLine + 1 &&
                                          blameModel.CurrentCommit?.Sha == sideSha);
        var sideCommit = blameModel.CurrentCommit!;
        WindowDriver.Press(browser, PhysicalKey.Enter);
        await driver.WaitForAsync(() =>
            model.DetailMode == BrowserDetailMode.History
            && firstHistory.IsBlamePinned
            && firstHistory.HasReachedEnd
            && !firstHistory.IsLoading
            && firstHistory.DiffLines is { Count: > 0 }
            && !firstHistory.IsDiffOutdated
            && firstHistory.SelectionNotice == $"Commit {sideCommit.ShortSha} from Blame is not listed in this path history.");
        await driver.WaitForAsync(() => diffView.IsEffectivelyVisible && diffView.ColoredTextCount > 0);
        var pinnedLines = Assert.IsType<SyntaxDiffLines>(firstHistory.DiffLines);
        var returnButton = historyView.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, "Return to history"));
        await driver.WaitForAsync(() => returnButton.IsEffectivelyVisible);

        var references = new[]
        {
            new WeakReference(browser),
            new WeakReference(model),
            new WeakReference(firstHistory),
            new WeakReference(firstHistory.Entries),
            new WeakReference(firstHistory.Entries[0]),
            new WeakReference(selectedEntries[0]),
            new WeakReference(selectedEntries[1]),
            new WeakReference(firstHistory.SelectedEntry),
            new WeakReference(compareLines),
            new WeakReference(compareLines.Syntax),
            new WeakReference(pinnedLines),
            new WeakReference(pinnedLines.Syntax),
            new WeakReference(blameModel),
            new WeakReference(blameModel.Lines),
            new WeakReference(blameModel.Model),
            new WeakReference(historyView),
            new WeakReference(diffPane),
            new WeakReference(diffView),
            new WeakReference(blameHost),
            new WeakReference(blameControl),
        };

        if (returnToHistory)
        {
            WindowDriver.Click(returnButton);
            await driver.WaitForAsync(() =>
                !firstHistory.IsBlamePinned
                && firstHistory.SelectionNotice is null
                && firstHistory.SelectedEntries.Count == 2
                && firstHistory.DiffHeader.StartsWith("Compare code.cs (file): ", StringComparison.Ordinal)
                && firstHistory.DiffLines is { Count: > 0 }
                && !firstHistory.IsDiffOutdated);
        }

        WindowDriver.Press(browser, PhysicalKey.W, WindowDriver.PlatformModifier);
        await driver.ConfirmCloseAsync(browser);
        await driver.WaitForAsync(() => FindBrowserOrDefault() is null);
        Assert.Null(model.History);
        Assert.False(model.IsBlameMode);
        Assert.Null(model.Blame);
        Assert.Empty(firstHistory.Entries);
        Assert.Empty(firstHistory.SelectedEntries);
        Assert.Null(firstHistory.SelectedEntry);
        Assert.Null(firstHistory.DiffLines);
        Assert.False(firstHistory.IsBlamePinned);
        Assert.Null(blameModel.Model);
        Assert.Null(blameModel.Lines);
        return references;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference[]> RunCloseDuringReadingCycleAsync(
        WindowDriver driver, TempRepo repo, string headSha, string oldSha)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async IAsyncEnumerable<FileHistoryCommit> Source(
            PathHistoryQuery query, [EnumeratorCancellation] CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            yield return HistoryCommit(headSha, "Edit", "code.cs");
            await gate.Task;
            throw new InvalidOperationException("late history failure after close");
        }

        var browser = await OpenControlledBrowserAsync(driver, repo, Source);
        var window = browser.Window;
        var model = browser.Model;
        var historyView = window.FindControl<RepoHistoryView>("HistoryView")!;
        await ClickTreeRowAsync(driver, window, model, "code.cs");
        WindowDriver.Press(window, PhysicalKey.Digit2, WindowDriver.PlatformModifier);
        await driver.WaitForAsync(() =>
            model.DetailMode == BrowserDetailMode.History
            && model.History is { IsLoading: true, Entries.Count: 1 } history
            && history.Entries[0].Sha == headSha);
        var historyModel = model.History!;
        var entries = historyModel.Entries;
        var entry = entries[0];
        var diffView = historyView.GetVisualDescendants().OfType<DiffViewControl>().SingleOrDefault();
        var references = new[]
        {
            new WeakReference(window),
            new WeakReference(model),
            new WeakReference(historyModel),
            new WeakReference(entries),
            new WeakReference(entry),
            new WeakReference(historyView),
            new WeakReference(diffView),
            new WeakReference(browser.Host),
        };

        window.Close();
        await driver.ConfirmCloseAsync(window);
        await driver.WaitForAsync(() => !window.IsVisible && !browser.Host.HasSubscribers);
        gate.TrySetResult();
        Task[] pending;
        lock (browser.Observed)
        {
            pending = [.. browser.Observed];
        }

        await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Null(model.History);
        Assert.Empty(historyModel.Entries);
        Assert.Null(historyModel.DiffLines);
        Assert.Empty(historyModel.SelectedEntries);
        Assert.False(browser.Host.HasSubscribers);
        model.Dispose();
        model.Dispose();
        historyModel.Dispose();
        historyModel.Dispose();
        Assert.Empty(historyModel.Entries);
        Assert.Null(model.History);
        return references;
    }

    private static LifetimeFixture CreateLifetimeRepo(TempRepo repo)
    {
        repo.Run("config", "core.autocrlf", "false");
        repo.WriteFile("code.cs", "// lifetime sample 1\npublic sealed class Sample\n{\n    public int Value = 1;\n}\n");
        repo.Commit("Base");
        repo.Branch("side");
        repo.WriteFile("code.cs", "// lifetime sample 2\npublic sealed class Sample\n{\n    public int Value = 1;\n}\n");
        repo.Commit("Main 1");
        repo.WriteFile("code.cs", "// lifetime sample 3\npublic sealed class Sample\n{\n    public int Value = 1;\n}\n");
        repo.Commit("Main 2");
        repo.Checkout("side");
        repo.WriteFile(
            "code.cs",
            "// lifetime sample 1\npublic sealed class Sample\n{\n    public int Value = 1;\n    public int Side = 1;\n}\n");
        repo.Commit("Side");
        var sideSha = Head(repo);
        repo.Checkout("main");
        repo.Run("merge", "--no-ff", "side", "-m", "Merge side");
        Assert.Contains("public int Side = 1;", File.ReadAllText(Path.Combine(repo.RepoPath, "code.cs")));
        return new LifetimeFixture(sideSha, 5);
    }

    private static string Head(TempRepo repo) => repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

    private static FileHistoryCommit HistoryCommit(string sha, string subject, string path) =>
        new(new Commit(sha, [], "Example Author", "author@example.com", DateTimeOffset.UnixEpoch, subject), path);

    private static async Task<(RepoBrowserWindow Browser, RepoBrowserViewModel Model)> OpenBrowserOnActiveTabAsync(
        WindowDriver driver)
    {
        driver.Press(PhysicalKey.E, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
        RepoBrowserWindow? browser = null;
        await driver.WaitForAsync(() => (browser = FindBrowserOrDefault()) is { IsActive: true });
        var model = Assert.IsType<RepoBrowserViewModel>(browser!.DataContext);
        await driver.WaitForAsync(() => model.CommitSha.Length > 0 && !model.IsContentsLoading);
        return (browser, model);
    }

    private static async Task ClickTreeRowAsync(
        WindowDriver driver, RepoBrowserWindow browser, RepoBrowserViewModel model, string name)
    {
        var list = browser.FindControl<ListBox>("TreeList")!;
        var row = model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Name == name);
        list.ScrollIntoView(row);
        list.UpdateLayout();
        var container = Assert.IsType<ListBoxItem>(list.ContainerFromItem(row));
        WindowDriver.Click(container);
        await driver.WaitForAsync(() => ReferenceEquals(model.SelectedRow, row) || model.SelectedRow?.Path == row.Path);
    }

    private static async Task<ControlledBrowser> OpenControlledBrowserAsync(
        WindowDriver driver,
        TempRepo repo,
        Func<PathHistoryQuery, CancellationToken, IAsyncEnumerable<FileHistoryCommit>> historySource)
    {
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath);
        var ops = new RepoTreeOps(repo.Runner);
        var host = new ControlledHost();
        var observed = new List<Task>();
        var dispatcher = new AvaloniaUiDispatcher();
        var syntax = new SyntaxService(dispatcher, SyntaxLoader.Create(_ => { }), _ => { });
        var dependencies = new RepoBrowserDependencies(dispatcher, syntax, new DiffDisplayViewModel());
        var model = new RepoBrowserViewModel(
            session,
            new RepoTreeCache(),
            host,
            "harbor",
            BrowserReference.Named("refs/heads/main"),
            _ => true,
            (value, token) => ops.ResolveCommitAsync(session.RepoPath, value, token),
            (treeish, token) => ops.ListAsync(session.RepoPath, treeish, token),
            describeError: (summary, _) => summary,
            observeChild: task =>
            {
                lock (observed)
                {
                    observed.Add(task);
                }
            },
            dependencies: dependencies,
            historySource: historySource);
        var window = new RepoBrowserWindow(model, BrowserWindowState.Default, 0, _ => { });
        window.Show();
        window.Activate();
        await driver.WaitForAsync(() => window.IsVisible && window.IsActive);
        await model.InitializeAsync();
        await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsEntries);
        return new ControlledBrowser(window, model, host, observed);
    }

    private static RepoBrowserWindow? FindBrowserOrDefault() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.Windows.OfType<RepoBrowserWindow>().SingleOrDefault()
            : null;

    private sealed record LifetimeFixture(string SideSha, int CommitCount);

    private sealed class ControlledHost : IRepoBrowserHost
    {
        public event Action? RefsChanged;

        public event Action? Closed;

        public bool HasSubscribers => RefsChanged is not null || Closed is not null;
    }

    private sealed class ControlledBrowser(
        RepoBrowserWindow window,
        RepoBrowserViewModel model,
        ControlledHost host,
        List<Task> observed)
    {
        public RepoBrowserWindow Window { get; } = window;

        public RepoBrowserViewModel Model { get; } = model;

        public ControlledHost Host { get; } = host;

        public List<Task> Observed { get; } = observed;
    }
}
