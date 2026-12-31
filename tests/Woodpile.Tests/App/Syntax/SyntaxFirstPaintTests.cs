using System.Diagnostics.CodeAnalysis;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App.Syntax;

/// <summary>What the user sees between a click and the colors, and what an action can do then.</summary>
[Trait("Category", "Integration")]
public sealed class SyntaxFirstPaintTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();
    private readonly GatedLoader _loader = new();
    private RepoTabViewModel? _tab;
    private SyntaxService? _service;

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
    }

    [Fact]
    public Task ChangesDiff_ThatReplacesAnother_ShowsWithItsColors() => UiThread.Run(async () =>
    {
        await ShowFirstAndCloseTheGateAsync();
        var shown = Track();

        Select("b.cs");
        await _loader.StartedAsync();
        Assert.Equal("a.cs", _tab!.ChangesDiffHeader);
        _loader.Release();
        await _ui.WaitForObservedAsync();

        Assert.Equal([("b.cs", true)], shown);
    });

    [Fact]
    public Task FirstChangesDiffInAnEmptyPane_OpensWithItsColors() => UiThread.Run(async () =>
    {
        await OpenChangesAsync();
        var shown = Track();

        Select("a.cs");
        await _loader.StartedAsync();
        Assert.Null(_tab!.ChangesDiffLines);
        _loader.Release();
        await _ui.WaitForObservedAsync();

        Assert.Equal([("a.cs", true)], shown);
    });

    [Fact]
    public Task FirstCommitDiffInAnEmptyPane_OpensWithItsColors() => UiThread.Run(async () =>
    {
        await OpenHistoryAsync();
        _loader.Close();
        Assert.Null(_tab!.CommitDetails.DiffLines);
        var shown = TrackCommitDiff();

        var select = _tab.SelectCommitByShaAsync(Sha("HEAD"));
        // The limit starts at the click on the commit, before git answers.
        var limit = Deadline;
        await _loader.StartedAsync();
        Assert.Same(limit, Deadline);
        _loader.Release();
        await select;
        await _ui.WaitForObservedAsync();

        Assert.Equal([true], shown);
    });

    [Fact]
    public Task FirstFileHistoryDiffInAnEmptyPane_OpensWithItsColors() => UiThread.Run(async () =>
    {
        await OpenHistoryAsync();
        _loader.Close();
        await _tab!.FileHistory.OpenAsync("a.cs");

        var show = _tab.FileHistory.ShowSelectionAsync([_tab.FileHistory.Entries[0]]);
        await _loader.StartedAsync();
        Assert.Null(_tab.FileHistory.DiffLines);
        _loader.Release();
        await show;

        var diff = Assert.IsType<SyntaxDiffLines>(_tab.FileHistory.DiffLines);
        Assert.NotNull(diff.Syntax.ColorsOf(0));
    });

    [Fact]
    public Task CommitLimitEndedBeforeGitAnswered_ShowsPlainTextAtOnce_AndAFileClickHasItsOwnLimit() => UiThread.Run(async () =>
    {
        await OpenHistoryAsync();
        _loader.Close();
        var shown = TrackCommitDiff();

        var select = _tab!.SelectCommitByShaAsync(Sha("HEAD"));
        Deadline.Tick();
        await select;
        await ShownAsync(() => _tab.CommitDetails.DiffLines is not null);

        // The gate is closed, so a second limit would keep the pane empty.
        Assert.Equal([false], shown);
        Assert.DoesNotContain(_ui.Timers, timer => timer.Interval == SyntaxService.MaxWait && timer.IsEnabled);

        var other = _tab.CommitDetails.CommitFileRows!.OfType<CommitFileRow>().Single(row => row.File.Path == "b.cs");
        _tab.CommitDetails.SetSelectedCommitRows([other], other);
        Assert.True(Deadline.IsEnabled);
        _loader.Release();
        await _ui.WaitForObservedAsync();

        Assert.Equal([false, true], shown);
    });

    [Fact]
    public Task LoadedText_ShowsAtTheDeadline_WithNoEmptyPaneBeforeIt() => UiThread.Run(async () =>
    {
        await ShowFirstAndCloseTheGateAsync();
        var shown = Track();

        Select("b.cs");
        await _loader.StartedAsync();
        Assert.Equal("a.cs", _tab!.ChangesDiffHeader);
        Deadline.Tick();
        await ShownAsync("b.cs");

        Assert.Equal([("b.cs", false)], shown);
        _loader.Release();
        View(_tab.ChangesDiffLines);
        await SettleAsync();
        Assert.NotNull(Assert.IsType<SyntaxDiffLines>(_tab.ChangesDiffLines).Syntax.ColorsOf(0));
    });

    [Fact]
    public Task TextThatComesAfterTheDeadline_ShowsAtOnce() => UiThread.Run(async () =>
    {
        await ShowFirstAndCloseTheGateAsync();

        Select("b.cs");
        // Before git answers.
        Deadline.Tick();

        Assert.Equal("b.cs", _tab!.ChangesDiffHeader);
        Assert.Null(_tab.ChangesDiffLines);
        Assert.False(_tab.IsChangesDiffOutdated);
        await ShownAsync("b.cs");
    });

    // No timer fires between two steps: a step is shorter than the pause and than the deadline.
    [Fact]
    public Task StepsInQuickSuccession_ShowEachPlainDiffWhenGitAnswers() => UiThread.Run(async () =>
    {
        await ShowFirstAndCloseTheGateAsync();
        Select("b.cs");
        await _loader.StartedAsync();

        // b.cs did not show yet, so the pane does not keep a.cs any longer.
        Select("c.cs");
        Assert.Null(_tab!.ChangesDiffLines);
        await ShownAsync("c.cs");
        View(_tab.ChangesDiffLines);

        foreach (var next in new[] { "a.cs", "b.cs", "c.cs" })
        {
            Select(next);
            Assert.NotNull(_tab.ChangesDiffLines);
            await ShownAsync(next);
            View(_tab.ChangesDiffLines);
        }
    });

    [Fact]
    public Task RefreshAfterAnEdit_ShowsTheNewTextByTheDeadline() => UiThread.Run(async () =>
    {
        await ShowFirstAndCloseTheGateAsync();
        var old = _tab!.ChangesDiffLines;
        _repo.WriteFile("a.cs", "int edited = 3;\n");

        await _tab.RefreshStatusAsync();
        await _loader.StartedAsync();
        Assert.Same(old, _tab.ChangesDiffLines);
        Deadline.Tick();
        while (ReferenceEquals(_tab.ChangesDiffLines, old) || _tab.ChangesDiffLines is null)
        {
            await Task.Delay(10);
        }

        Assert.Contains(_tab.ChangesDiffLines, line => line.Text == "int edited = 3;");
    });

    [Fact]
    public Task OtherFileDuringTheWait_ShowsOnlyTheNewestDiff() => UiThread.Run(async () =>
    {
        await ShowFirstAndCloseTheGateAsync();
        var shown = Track();

        Select("b.cs");
        await _loader.StartedAsync();
        Select("c.cs");
        _loader.Release();
        await SettleAsync();

        Assert.Equal("c.cs", _tab!.ChangesDiffHeader);
        Assert.Equal(["c.cs"], shown.Select(diff => diff.Header));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task CommitDiff_KeepsTheOldOneUntilTheColorsOrTheDeadline(bool colorsInTime) => UiThread.Run(async () =>
    {
        await OpenHistoryAsync();
        await _tab!.SelectCommitByShaAsync(Sha("HEAD~1"));
        await _ui.WaitForObservedAsync();
        EndThePause();
        var old = _tab.CommitDetails.DiffLines;
        Assert.NotNull(old);
        _loader.Close();
        var shown = TrackCommitDiff();

        var select = _tab.SelectCommitByShaAsync(Sha("HEAD"));
        await _loader.StartedAsync();
        Assert.Same(old, _tab.CommitDetails.DiffLines);
        Assert.True(_tab.IsShownDiffOutdated);
        if (colorsInTime)
        {
            _loader.Release();
        }
        else
        {
            Deadline.Tick();
        }

        await select;
        while (ReferenceEquals(_tab.CommitDetails.DiffLines, old))
        {
            await Task.Delay(10);
        }

        Assert.Equal([colorsInTime], shown);
        Assert.False(_tab.IsShownDiffOutdated);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task FileHistoryDiff_KeepsTheOldOneUntilTheColorsOrTheDeadline(bool colorsInTime) => UiThread.Run(async () =>
    {
        await OpenHistoryAsync();
        await _tab!.FileHistory.OpenAsync("a.cs");
        await _tab.FileHistory.ShowSelectionAsync([_tab.FileHistory.Entries[1]]);
        EndThePause();
        var old = _tab.FileHistory.DiffLines;
        Assert.NotNull(old);
        _loader.Close();

        var show = _tab.FileHistory.ShowSelectionAsync([_tab.FileHistory.Entries[0]]);
        await _loader.StartedAsync();
        Assert.Same(old, _tab.FileHistory.DiffLines);
        Assert.True(_tab.IsShownDiffOutdated);
        if (colorsInTime)
        {
            _loader.Release();
        }
        else
        {
            Deadline.Tick();
        }

        await show;

        var diff = Assert.IsType<SyntaxDiffLines>(_tab.FileHistory.DiffLines);
        Assert.NotSame(old, diff);
        Assert.Equal(colorsInTime, diff.Syntax.ColorsOf(0) is not null);
        Assert.False(_tab.IsShownDiffOutdated);
    });

    [Fact]
    public Task OldDiffOnScreenDuringTheWait_TakesNoAction() => UiThread.Run(async () =>
    {
        await OpenChangesAsync();
        _loader.Release();
        Select("a.cs");
        await _ui.WaitForObservedAsync();
        EndThePause();
        var old = _tab!.ChangesDiffLines;
        var shownBefore = _tab.CaptureShownDiff()!;
        var changedLines = Enumerable.Range(0, old!.Count).ToArray();
        _tab.SetWorkingDiffSelection(changedLines);
        Assert.True(_tab.CanApplySelectedLines);

        _loader.Close();
        Select("b.cs");
        await _loader.StartedAsync();

        // The old diff is still there, with its own name.
        Assert.Same(old, _tab.ChangesDiffLines);
        Assert.Equal("a.cs", _tab.ChangesDiffHeader);
        Assert.Empty(_tab.WorkingDiffHunks);
        Assert.Null(_tab.CaptureShownDiff());
        _tab.SetWorkingDiffSelection(changedLines);
        Assert.False(_tab.HasSelectedLines);
        Assert.True(_tab.IsChangesDiffOutdated);
        Assert.True(_tab.IsShownDiffOutdated);
        Assert.False(await _tab.ApplyHunkAsync(shownBefore, 0));
        Assert.Empty(_repo.Run("diff", "--cached").StandardOutput);

        _loader.Release();
        await SettleAsync();
        Assert.Equal("b.cs", _tab.ChangesDiffHeader);
        Assert.Equal("b.cs", _tab.CaptureShownDiff()!.Change.Path);
        Assert.False(_tab.IsShownDiffOutdated);
    });

    [Fact]
    public Task SecondMoveBeforeTheDiffShowed_ClearsTheOldDiffAtOnce() => UiThread.Run(async () =>
    {
        await ShowFirstAndCloseTheGateAsync();

        Select("b.cs");
        Assert.Equal("a.cs", _tab!.ChangesDiffHeader);
        Select("c.cs");

        Assert.Equal("c.cs", _tab.ChangesDiffHeader);
        Assert.Null(_tab.ChangesDiffLines);
        // The run goes on with an empty pane, and still nothing waits.
        Select("b.cs");
        Select("c.cs");
        Assert.DoesNotContain(_ui.Timers, timer => timer.Interval == SyntaxService.MaxWait && timer.IsEnabled);
        _loader.Release();
        await SettleAsync();
        Assert.Equal("c.cs", _tab.ChangesDiffHeader);
        Assert.NotNull(_tab.ChangesDiffLines);
    });

    // A step from an empty pane while the limit of the first click runs is a quick step:
    // the first deadline stays, so the text shows without a second full limit.
    [Fact]
    public Task RapidStepsInChangesFromAnEmptyPane_KeepTheFirstLimit() => UiThread.Run(async () =>
    {
        await OpenChangesAsync();
        _loader.Close();
        Select("a.cs");
        await _loader.StartedAsync();
        Assert.Null(_tab!.ChangesDiffLines);
        var limit = Deadline;
        var starts = limit.StartCount;

        Select("b.cs");
        await ShownAsync("b.cs");

        Assert.Equal("b.cs", _tab.ChangesDiffHeader);
        Assert.NotNull(_tab.ChangesDiffLines);
        Assert.Equal(starts, limit.StartCount);
    });

    [Fact]
    public Task RapidFileClicksInCommitFromAnEmptyPane_KeepTheFirstLimit() => UiThread.Run(async () =>
    {
        await OpenHistoryAsync();
        _loader.Close();

        var select = _tab!.SelectCommitByShaAsync(Sha("HEAD"));
        await _loader.StartedAsync();
        Assert.Null(_tab.CommitDetails.DiffLines);
        var limit = Deadline;
        var starts = limit.StartCount;

        var other = _tab.CommitDetails.CommitFileRows!.OfType<CommitFileRow>().Single(row => row.File.Path == "b.cs");
        _tab.CommitDetails.SetSelectedCommitRows([other], other);
        await select;
        await _ui.WaitForObservedAsync();

        Assert.Equal("b.cs", _tab.CommitDetails.DiffHeader);
        Assert.NotNull(_tab.CommitDetails.DiffLines);
        Assert.Equal(starts, limit.StartCount);
    });

    [Fact]
    public Task RapidStepsInFileHistoryFromAnEmptyPane_KeepTheFirstLimit() => UiThread.Run(async () =>
    {
        await OpenHistoryAsync();
        _loader.Close();
        await _tab!.FileHistory.OpenAsync("a.cs");

        _ = _tab.FileHistory.ShowSelectionAsync([_tab.FileHistory.Entries[0]]);
        await _loader.StartedAsync();
        Assert.Null(_tab.FileHistory.DiffLines);
        var limit = Deadline;
        var starts = limit.StartCount;

        await _tab.FileHistory.ShowSelectionAsync([_tab.FileHistory.Entries[1]]);

        Assert.NotNull(_tab.FileHistory.DiffLines);
        Assert.Equal(starts, limit.StartCount);
    });

    private async Task ShowFirstAndCloseTheGateAsync()
    {
        await OpenChangesAsync();
        _loader.Release();
        Select("a.cs");
        await _ui.WaitForObservedAsync();
        EndThePause();
        _loader.Close();
    }

    [Fact]
    public Task Refresh_WithTheSameContent_KeepsTheShownLines() => UiThread.Run(async () =>
    {
        await OpenChangesAsync();
        _loader.Release();
        Select("a.cs");
        await _ui.WaitForObservedAsync();
        var shown = Track();

        await _tab!.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();

        Assert.Empty(shown);
    });

    // The one limit of the old content.
    private InlineUiTimer Deadline => _ui.Timers.Single(timer => timer.Interval == SyntaxService.MaxWait && timer.IsEnabled);

    private string Sha(string revision) => _repo.Run("rev-parse", revision).StandardOutput.Trim();

    private async Task OpenHistoryAsync()
    {
        _repo.WriteFile("a.cs", "int before = 1;\n");
        _repo.Commit("Add a file");
        _repo.WriteFile("a.cs", "int first = 2;\n");
        _repo.Commit("Change it");
        _repo.WriteFile("a.cs", "int second = 3;\n");
        _repo.WriteFile("b.cs", "int other = 4;\n");
        _repo.Commit("Change it again");
        _tab = await OpenTabAsync();
        _loader.Release();
        await _tab.LoadHistoryAsync();

        // The history selects the newest commit by itself. A test starts with that done and the pane empty.
        await _ui.WaitForObservedAsync();
        _tab.CommitDetails.SelectedCommit = null;
        EndThePause();
    }

    private Task ShownAsync(string header) =>
        ShownAsync(() => _tab!.ChangesDiffHeader == header && _tab.ChangesDiffLines is not null);

    // Git is real here, so the answer comes when it comes. The gate of the loader does not hold the text.
    private static async Task ShownAsync(Func<bool> isShown)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!isShown())
        {
            await Task.Delay(10, limit.Token);
        }
    }

    // Each time the commit view gets lines: whether they came with their colors.
    private List<bool> TrackCommitDiff()
    {
        var shown = new List<bool>();
        _tab!.CommitDetails.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(CommitDetailsViewModel.DiffLines) && _tab.CommitDetails.DiffLines is { } lines)
            {
                shown.Add((lines as SyntaxDiffLines)?.Syntax.ColorsOf(0) is not null);
            }
        };
        return shown;
    }

    // As the view does when it draws the lines: it asks for their colors.
    private static void View(IReadOnlyList<DiffLine>? lines) => Assert.IsType<SyntaxDiffLines>(lines).Syntax.Show(0, 0);

    private async Task OpenChangesAsync()
    {
        _repo.WriteFile("a.cs", "int before = 1;\n");
        _repo.WriteFile("b.cs", "int before = 1;\n");
        _repo.WriteFile("c.cs", "int before = 1;\n");
        _repo.Commit("Add files");
        _repo.WriteFile("a.cs", "int a = 2;\n");
        _repo.WriteFile("b.cs", "int b = 2;\n");
        _repo.WriteFile("c.cs", "int c = 2;\n");
        _tab = await OpenTabAsync();
        _tab.ShowWorkspace(changes: true);
        await _tab.RefreshStatusAsync();
    }

    private async Task<RepoTabViewModel> OpenTabAsync()
    {
        var tab = await TestTab.OpenAsync(_repo, _ui, _service = new SyntaxService(_ui, _loader, _ => { }));
        return tab;
    }

    private void Select(string path)
    {
        // As the list does: a status refresh keeps the selection of the rows.
        var row = _tab!.UnstagedRows!.OfType<ChangeFileRow>().Single(row => row.File.Path == path);
        _tab.SelectChangeRows(isStaged: false, [row], row);
    }

    // Each time the view gets lines: the name over them, and whether they came with their colors.
    private List<(string Header, bool Colored)> Track()
    {
        var shown = new List<(string, bool)>();
        _tab!.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RepoTabViewModel.ChangesDiffLines) && _tab.ChangesDiffLines is { } lines)
            {
                shown.Add((_tab.ChangesDiffHeader, (lines as SyntaxDiffLines)?.Syntax.ColorsOf(0) is not null));
            }
        };
        return shown;
    }

    private void EndThePause()
    {
        if (_service!.Pause is InlineUiTimer { IsEnabled: true } pause)
        {
            pause.Tick();
        }
    }

    // A diff that follows another one soon gets its colors when the pause ends.
    private async Task SettleAsync()
    {
        var work = _ui.WaitForObservedAsync();
        while (!work.IsCompleted)
        {
            EndThePause();
            await Task.WhenAny(work, Task.Delay(10));
        }

        await work;
    }

    /// <summary>The real loader, which ends a load only while the gate is open.</summary>
    [SuppressMessage("Design", "CA1001", Justification = "A load that the test left behind can still use the semaphore, which has no wait handle to free.")]
    private sealed class GatedLoader : ISyntaxLoader
    {
        private readonly SyntaxLoader _loader = HighlightFixture.CreateLoader(_ => { });
        private readonly SemaphoreSlim _started = new(0);
        private TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int MaxFileBytes
        {
            get => _loader.MaxFileBytes;
            set => _loader.MaxFileBytes = value;
        }

        public SyntaxColorScheme Scheme => _loader.Scheme;

        public void ClearCache() => _loader.ClearCache();

        public void Release() => _gate.TrySetResult();

        public void Close()
        {
            while (_started.Wait(0))
            {
            }

            _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public async Task StartedAsync() =>
            Assert.True(await _started.WaitAsync(TimeSpan.FromSeconds(30)), "No load started.");

        public async Task<SyntaxFileColors> LoadAsync(
            SyntaxRepository repository,
            SyntaxFileSource source,
            int oldLines,
            int newLines,
            Action? onLargeFile = null,
            CancellationToken cancellationToken = default)
        {
            var gate = _gate.Task;
            _started.Release();
            await gate.WaitAsync(cancellationToken);
            return await _loader.LoadAsync(repository, source, oldLines, newLines, onLargeFile, cancellationToken);
        }
    }
}
