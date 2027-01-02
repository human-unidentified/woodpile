using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.App.Syntax;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

/// <summary>The ignore options of a diff: what it shows, and that it never becomes a patch.</summary>
[Trait("Category", "Integration")]
public sealed class DiffWhitespaceGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();

    public DiffWhitespaceGitTests() =>
        SharedStart.CopyTo(_repo, nameof(DiffWhitespaceGitTests), repo => repo.Run("config", "core.autocrlf", "false"));

    public void Dispose() => _repo.Dispose();

    [Theory]
    [InlineData("one\r\ntwo\r\n", DiffWhitespace.IgnoreLineEndings)]
    [InlineData("one\r\ntwo\r\n", DiffWhitespace.IgnoreAll)]
    [InlineData("  one\ntwo  \n", DiffWhitespace.IgnoreAll)]
    public Task FileWithOnlyHiddenChanges_StaysInTheList_AndSaysWhy(string changed, DiffWhitespace whitespace) => UiThread.Run(async () =>
    {
        Commit("one\ntwo\n", "a.txt");
        _repo.WriteFile("a.txt", changed);
        using var tab = await OpenAsync(whitespace);

        var change = Assert.Single(tab.UnstagedChanges);
        await SelectAsync(tab, change);

        Assert.Empty(tab.ChangesDiffLines!);
        Assert.Equal("Only whitespace changes. They are hidden.", tab.ChangesDiffHiddenNotice);
        Assert.Null(tab.CaptureShownDiff());
        Assert.Empty(tab.WorkingDiffHunks);
    });

    [Fact]
    public Task SpaceChange_IsNotHidden_ByTheLineEndingOption() => UiThread.Run(async () =>
    {
        Commit("one\ntwo\n", "a.txt");
        _repo.WriteFile("a.txt", "  one\ntwo\n");
        using var tab = await OpenAsync(DiffWhitespace.IgnoreLineEndings);

        await SelectAsync(tab, tab.UnstagedChanges.Single());

        Assert.Null(tab.ChangesDiffHiddenNotice);
        Assert.Contains(tab.ChangesDiffLines!, line => line.Kind == DiffLineKind.Added);
    });

    [Fact]
    public Task MixedFile_ShowsTheOtherChanges_AndRefusesHunksAndLines() => UiThread.Run(async () =>
    {
        Commit("one\ntwo\n", "a.txt");
        _repo.WriteFile("a.txt", "one  \nTWO\n");
        using var tab = await OpenAsync(DiffWhitespace.Exact);
        var change = tab.UnstagedChanges.Single();
        await SelectAsync(tab, change);
        var exact = tab.CaptureShownDiff()!;
        Assert.Null(tab.PartialActionsBlockedReason);

        tab.DiffWhitespace = DiffWhitespace.IgnoreAll;
        // The diff that was taken before the option changed must not act any more.
        await Assert.ThrowsAsync<InvalidOperationException>(() => tab.ApplyHunkAsync(exact, 0, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tab.DiscardHunkAsync(exact, 0, TestContext.Current.CancellationToken));
        await _ui.WaitForObservedAsync();

        Assert.Equal(["TWO"], tab.ChangesDiffLines!.Where(line => line.Kind == DiffLineKind.Added).Select(line => line.Text));
        Assert.Null(tab.ChangesDiffHiddenNotice);
        tab.SetWorkingDiffSelection([.. Enumerable.Range(0, tab.ChangesDiffLines!.Count)]);
        var shown = tab.CaptureShownDiff()!;
        Assert.Equal(PartialChangeOps.HiddenChangesReason, tab.PartialActionsBlockedReason);
        Assert.Equal(PartialChangeOps.HiddenChangesReason, tab.PartialDiscardBlockedReason);
        Assert.False(tab.CanApplySelectedLines);
        Assert.False(tab.CanDiscardSelectedLines);
        await Assert.ThrowsAsync<InvalidOperationException>(() => tab.ApplyHunkAsync(shown, 0, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tab.ApplySelectedLinesAsync(shown, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tab.DiscardHunkAsync(shown, 0, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tab.DiscardSelectedLinesAsync(shown, TestContext.Current.CancellationToken));
        Assert.Empty(_repo.Run("diff", "--cached").StandardOutput);
        Assert.Equal("one  \nTWO\n", Read("a.txt"));

        // A whole file action takes all changes.
        await tab.StageFilesAsync(["a.txt"]);
        Assert.Equal("one  \nTWO\n", _repo.Run("show", ":a.txt").StandardOutput);
    });

    [Fact]
    public Task DiffWithIgnoredChanges_NeverBecomesAPatch() => UiThread.Run(async () =>
    {
        Commit("one\ntwo\n", "a.txt");
        _repo.WriteFile("a.txt", "one  \nTWO\n");
        var parser = new DiffParser(_repo.Runner);
        var file = (await parser.ReadWorkingDiffAsync(_repo.RepoPath, "a.txt", whitespace: DiffWhitespace.IgnoreAll)).Single();
        var groups = new[] { PatchBuilder.WholeHunk(file, 0) };
        var operations = new PartialChangeOps(_repo.Runner);

        Assert.True(file.IgnoresWhitespace);
        Assert.Throws<InvalidOperationException>(() => PatchBuilder.Build(file, groups));
        await Assert.ThrowsAsync<InvalidOperationException>(() => operations.ApplyToIndexAsync(_repo.RepoPath, file, groups, unstage: false, cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => operations.DiscardAsync(_repo.RepoPath, file, groups, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(_repo.Run("diff", "--cached").StandardOutput);
        Assert.Equal("one  \nTWO\n", Read("a.txt"));
    });

    [Fact]
    public Task RenamedFileWithHiddenChanges_KeepsItsText() => UiThread.Run(async () =>
    {
        Commit("one\ntwo\nthree\nfour\n", "a.txt");
        _repo.Run("mv", "a.txt", "b.txt");
        _repo.WriteFile("b.txt", "one  \ntwo\nthree\nfour\n");
        _repo.Run("add", "-A");
        using var tab = await OpenAsync(DiffWhitespace.IgnoreAll);

        await SelectAsync(tab, tab.StagedChanges.Single());

        Assert.Equal("Renamed from a.txt.", Assert.Single(tab.ChangesDiffLines!).Text);
        Assert.NotNull(tab.ChangesDiffHiddenNotice);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RealEditAfterTheNotice_ShowsUpOnTheNextStatusRefresh(bool twoFiles) => UiThread.Run(async () =>
    {
        string[] paths = twoFiles ? ["a.txt", "b.txt"] : ["a.txt"];
        Commit("one\ntwo\n", paths);
        foreach (var path in paths)
        {
            _repo.WriteFile(path, "one  \ntwo\n");
        }

        using var tab = await OpenAsync(DiffWhitespace.IgnoreAll);
        // A status refresh keeps a selection of rows, not one from SetSelectedChanges.
        tab.SelectChangeRows(false, [.. tab.UnstagedRows!.Cast<ITreeRow>()], added: null);
        await _ui.WaitForObservedAsync();
        var lines = tab.ChangesDiffLines;
        var notice = tab.ChangesDiffHiddenNotice;
        Assert.NotNull(notice);

        await tab.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();
        // No reload, so the notice does not flicker.
        Assert.Same(lines, tab.ChangesDiffLines);
        Assert.Equal(notice, tab.ChangesDiffHiddenNotice);

        _repo.WriteFile(paths[^1], "one  \ntwo\nREAL WORK\n");
        await tab.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();

        Assert.Contains(tab.ChangesDiffLines!, line => line.Text == "REAL WORK");
        Assert.Equal(twoFiles, tab.ChangesDiffHiddenNotice is not null);
    });

    [Fact]
    public Task ModeChangeWithHiddenChanges_KeepsItsText() => UiThread.Run(async () =>
    {
        Commit("one\ntwo\n", "a.sh", "b.sh");
        _repo.WriteFile("a.sh", "one  \ntwo\n");
        _repo.Run("add", "a.sh");
        _repo.Run("update-index", "--chmod=+x", "a.sh");
        using var tab = await OpenAsync(DiffWhitespace.IgnoreAll);

        await SelectAsync(tab, tab.StagedChanges.Single());

        Assert.Equal("The file mode changed. Whitespace changes are hidden.", tab.ChangesDiffHiddenNotice);
    });

    [Fact]
    public Task LineActions_ComeBack_WhenTheOptionsAreOffAgain() => UiThread.Run(async () =>
    {
        Commit("one\ntwo\n", "a.txt");
        _repo.WriteFile("a.txt", "one  \nTWO\n");
        using var tab = await OpenAsync(DiffWhitespace.IgnoreAll);
        await SelectAsync(tab, tab.UnstagedChanges.Single());
        Assert.NotNull(tab.PartialActionsBlockedReason);

        tab.DiffWhitespace = DiffWhitespace.Exact;
        await _ui.WaitForObservedAsync();
        tab.SetWorkingDiffSelection([.. Enumerable.Range(0, tab.ChangesDiffLines!.Count)]);

        Assert.Null(tab.PartialActionsBlockedReason);
        Assert.Null(tab.PartialDiscardBlockedReason);
        Assert.True(tab.CanApplySelectedLines);
        Assert.True(tab.CanDiscardSelectedLines);
        await tab.ApplySelectedLinesAsync(tab.CaptureShownDiff()!);
        Assert.Equal("one  \nTWO\n", _repo.Run("show", ":a.txt").StandardOutput);
    });

    [Fact]
    public Task CommitAndFileHistoryDiffs_FollowTheOptions() => UiThread.Run(async () =>
    {
        Commit("one\ntwo\n", "a.txt", "b.txt");
        _repo.WriteFile("a.txt", "  one\ntwo\n");
        _repo.WriteFile("b.txt", "one\nTWO\n");
        _repo.Commit("Change both");
        var sha = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        using var tab = await OpenAsync(DiffWhitespace.IgnoreAll);
        await tab.LoadHistoryAsync();
        await tab.SelectCommitByShaAsync(sha);
        await _ui.WaitForObservedAsync();

        // The first file of the commit has only hidden changes. It stays in the list.
        Assert.Equal(2, tab.CommitDetails.CommitFileRows!.Count);
        Assert.Empty(tab.CommitDetails.DiffLines!);
        Assert.NotNull(tab.CommitDetails.DiffHiddenNotice);

        tab.CommitDetails.SelectCommitRows(tab.CommitDetails.CommitFileRows!.Cast<ITreeRow>().ToArray());
        await _ui.WaitForObservedAsync();
        Assert.Contains(tab.CommitDetails.DiffLines!, line => line.Text == "Only whitespace changes. They are hidden.");
        Assert.Contains(tab.CommitDetails.DiffLines!, line => line.Text == "TWO");
        Assert.NotNull(tab.CommitDetails.DiffHiddenNotice);

        await tab.FileHistory.OpenAsync("a.txt");
        await tab.FileHistory.ShowSelectionAsync([tab.FileHistory.Entries[0]]);
        Assert.Contains(tab.FileHistory.DiffLines!, line => WhitespaceDiff.IsHiddenLine(line));
        Assert.DoesNotContain(
            tab.FileHistory.DiffLines!,
            line => line.Kind is DiffLineKind.Added or DiffLineKind.Removed or DiffLineKind.HunkHeader);
        Assert.NotNull(tab.FileHistory.DiffHiddenNotice);

        tab.DiffWhitespace = DiffWhitespace.Exact;
        await _ui.WaitForObservedAsync();
        Assert.Null(tab.CommitDetails.DiffHiddenNotice);
        Assert.Null(tab.FileHistory.DiffHiddenNotice);
        Assert.Contains(tab.CommitDetails.DiffLines!, line => line.Text == "  one");
        Assert.Contains(tab.FileHistory.DiffLines!, line => line.Text == "  one");
    });

    [Fact]
    public Task ChangedOption_ReadsAndParsesNoColorsAgain() => UiThread.Run(async () =>
    {
        Commit("int one = 1;\nint two = 2;\n", "a.cs");
        _repo.WriteFile("a.cs", "int one = 1;  \nint two = 3;\n");
        _repo.Commit("Change");
        var counts = new SyntaxCounts();
        var service = new SyntaxService(_ui, counts, _ => { });
        using var tab = await TestTab.OpenAsync(_repo, _ui, service);
        await tab.FileHistory.OpenAsync("a.cs");
        await tab.FileHistory.ShowSelectionAsync([tab.FileHistory.Entries[0]]);
        await ShowColorsAsync(service, tab.FileHistory.DiffLines);
        var parses = counts.Parses;
        Assert.Equal(2, parses);

        tab.DiffWhitespace = DiffWhitespace.IgnoreAll;
        await _ui.WaitForObservedAsync();
        await ShowColorsAsync(service, tab.FileHistory.DiffLines);

        Assert.DoesNotContain(tab.FileHistory.DiffLines!, line => line is { Kind: DiffLineKind.Added, Text: "int one = 1;  " });
        Assert.Equal(parses, counts.Parses);
    });

    private async Task ShowColorsAsync(SyntaxService service, IReadOnlyList<DiffLine>? lines)
    {
        Assert.IsType<SyntaxDiffLines>(lines).Syntax.Show(0, 0);
        if (service.Pause is InlineUiTimer { IsEnabled: true } pause)
        {
            pause.Tick();
        }

        await _ui.WaitForObservedAsync();
    }

    private async Task<RepoTabViewModel> OpenAsync(DiffWhitespace whitespace)
    {
        var tab = await TestTab.OpenAsync(_repo, _ui);
        tab.DiffWhitespace = whitespace;
        await tab.RefreshStatusAsync();
        return tab;
    }

    private async Task SelectAsync(RepoTabViewModel tab, FileChangeItem change)
    {
        tab.SetSelectedChanges([change], change);
        await _ui.WaitForObservedAsync();
    }

    private string Read(string path) => File.ReadAllText(Path.Combine(_repo.RepoPath, path));

    private void Commit(string content, params string[] paths)
    {
        foreach (var path in paths)
        {
            _repo.WriteFile(path, content);
        }

        _repo.Commit("Add files");
    }
}
