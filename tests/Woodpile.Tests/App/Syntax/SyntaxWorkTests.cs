using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App.Syntax;

/// <summary>Counts the git calls, requests and parses of the colors, so that no work is done twice.</summary>
[Trait("Category", "Integration")]
public sealed class SyntaxWorkTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();
    private readonly MemoryCommandLog _log = new();
    private SyntaxCounts _counts = new();
    private RepoTabViewModel? _tab;
    private SyntaxService? _service;
    private DiffSyntax? _drawn;

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
    }

    // Only the color loader asks git for blobs in these flows, with one process for each request.
    private int GitCalls => _log.Entries.Count(entry => entry.Arguments.Contains("cat-file"));

    [Fact]
    public Task WorkingDiff_IsReadAndParsedOnce() => UiThread.Run(async () =>
    {
        Commit("int before = 1;\n", "a.cs");
        Commit("int other = 1;\n", "b.cs");
        _repo.WriteFile("a.cs", "int a = 2;\n");
        _repo.WriteFile("b.cs", "int b = 2;\n");
        await OpenChangesAsync();

        await SelectChangeAsync("a.cs");
        await DelayEndsAsync();

        // One blob. The new side is the file on disk.
        AssertWork(requests: 1, gitCalls: 1, parses: 2);
        Draw(_tab!.ChangesDiffLines);
        Assert.False(Pause.IsEnabled);

        await SelectChangeAsync("b.cs");
        await DelayEndsAsync();
        AssertWork(requests: 2, gitCalls: 2, parses: 4);

        await SelectChangeAsync("a.cs");
        await DelayEndsAsync();
        AssertWork(requests: 3, gitCalls: 2, parses: 4);
        Assert.Equal(_counts.ExpectedColorMappings, _counts.ColorMappings);
    });

    [Fact]
    public Task CommitDiff_IsReadAndParsedOnce() => UiThread.Run(async () =>
    {
        Commit("int before = 1;\n", "a.cs");
        var first = Commit("int first = 1;\n", "a.cs");
        var second = Commit("int second = 1;\n", "a.cs");
        await OpenHistoryAsync();

        await SelectCommitAsync(first);
        await DelayEndsAsync();

        AssertWork(requests: 1, gitCalls: 1, parses: 2);

        await SelectCommitAsync(second);
        await DelayEndsAsync();
        // The blob of the first commit is the old side here, and it is cached.
        AssertWork(requests: 2, gitCalls: 2, parses: 3);

        await SelectCommitAsync(first);
        await DelayEndsAsync();
        await _tab!.RefreshInfoAsync();
        await _ui.WaitForObservedAsync();
        Draw(_tab.CommitDetails.DiffLines);
        await DelayEndsAsync();

        Assert.Equal((2, 3), (GitCalls, _counts.Parses));
        Assert.Equal(_counts.ExpectedColorMappings, _counts.ColorMappings);
    });

    [Fact]
    public Task Refresh_WithNoChangeOfTheShownFile_AsksForNothing() => UiThread.Run(async () =>
    {
        Commit("int before = 1;\n", "a.cs");
        _repo.WriteFile("a.cs", "int a = 2;\n");
        await OpenChangesAsync();
        await SelectChangeAsync("a.cs");
        await DelayEndsAsync();
        var shown = _tab!.ChangesDiffLines;

        await _tab.RefreshStatusAsync();
        await _tab.RefreshInfoAsync();
        await _ui.WaitForObservedAsync();
        Draw(_tab.ChangesDiffLines);

        Assert.Same(shown, _tab.ChangesDiffLines);
        Assert.False(Pause.IsEnabled);
        AssertWork(requests: 1, gitCalls: 1, parses: 2);
    });

    [Fact]
    public Task UntrackedFile_IsParsedOnce() => UiThread.Run(async () =>
    {
        _repo.WriteFile("new.cs", "int fresh = 1;\n");
        _repo.WriteFile("other.cs", "int other = 1;\n");
        await OpenChangesAsync();
        await SelectChangeAsync("new.cs");
        await DelayEndsAsync();
        var shown = _tab!.ChangesDiffLines;

        await _tab.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();
        Draw(_tab.ChangesDiffLines);
        Assert.Same(shown, _tab.ChangesDiffLines);
        Assert.False(Pause.IsEnabled);
        AssertWork(requests: 1, gitCalls: 0, parses: 1);

        await SelectChangeAsync("other.cs");
        await DelayEndsAsync();
        await SelectChangeAsync("new.cs");
        await DelayEndsAsync();

        AssertWork(requests: 3, gitCalls: 0, parses: 2);
    });

    [Fact]
    public Task SelectionAndRefresh_BeforeTheDelayEnds_MakeOneRequest() => UiThread.Run(async () =>
    {
        _repo.WriteFile("new.cs", "int fresh = 1;\n");
        await OpenChangesAsync();

        await SelectChangeAsync("new.cs");
        await _tab!.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();
        Draw(_tab.ChangesDiffLines);
        await DelayEndsAsync();

        AssertWork(requests: 1, gitCalls: 0, parses: 1);
    });

    [Fact]
    public Task HeldDownKey_OverFortyCommits_ParsesTheFirstAndTheLast() => UiThread.Run(async () =>
    {
        Commit("int before = 1;\n", "a.cs");
        var commits = Enumerable.Range(1, 41).Select(i => Commit($"int value = {i};\n", "a.cs")).Reverse().ToArray();
        _tab = await OpenAsync();
        await _tab.LoadHistoryAsync();

        // The first press. The colors start at once.
        await SelectCommitAsync(commits[0]);

        // Held: each press comes before the diff of the one before can show. The pause of the service never
        // ends here, because its timer is a fake, so no load of the machine can end it.
        foreach (var commit in commits.Skip(1))
        {
            await _tab.SelectCommitByShaAsync(commit);
        }

        await LastPressAsync();

        AssertWork(requests: 2, gitCalls: 2, parses: 4);
    });

    [Fact]
    public Task BlobOverTheSizeLimit_IsAskedOnce() => UiThread.Run(async () =>
    {
        _counts = new SyntaxCounts(maxFileBytes: 8);
        Commit("int before = 1;\n", "a.cs");
        var first = Commit("int first = 1;\n", "a.cs");
        var second = Commit("int second = 1;\n", "a.cs");
        await OpenHistoryAsync();

        await SelectCommitAsync(first);
        await DelayEndsAsync();
        await SelectCommitAsync(second);
        await DelayEndsAsync();
        var calls = GitCalls;
        await SelectCommitAsync(first);
        await DelayEndsAsync();

        Assert.Equal((calls, 0), (GitCalls, _counts.Parses));
    });

    private InlineUiTimer Pause => Assert.IsType<InlineUiTimer>(_service!.Pause);

    private Task<RepoTabViewModel> OpenAsync() => TestTab.OpenAsync(
        _repo,
        _ui,
        _service = new SyntaxService(_ui, _counts, _ => { }),
        new GitRunner(_repo.Runner.ExecutablePath, _log));

    // The history selects HEAD by itself and does not wait for its diff. A HEAD with no files has no diff,
    // so that load cannot add to the counts of a test.
    private async Task OpenHistoryAsync()
    {
        _repo.Run("commit", "--quiet", "--allow-empty", "-m", "Top");
        _tab = await OpenAsync();
        await _tab.LoadHistoryAsync();
        await _ui.WaitForObservedAsync();
    }

    private async Task OpenChangesAsync()
    {
        _tab = await OpenAsync();
        _tab.ShowWorkspace(changes: true);
        await _tab.RefreshStatusAsync();
    }

    private async Task SelectChangeAsync(string path)
    {
        // As the list does: a status refresh keeps the selection of the rows.
        var change = _tab!.UnstagedChanges.Single(file => file.Path == path);
        var row = _tab.UnstagedRows!.OfType<ChangeFileRow>().Single(row => row.File == change);
        _tab.SelectChangeRows(isStaged: false, [row], row);
        await _ui.WaitForObservedAsync();
        Draw(_tab.ChangesDiffLines);
    }

    private async Task SelectCommitAsync(string sha)
    {
        await _tab!.SelectCommitByShaAsync(sha);
        await _ui.WaitForObservedAsync();
        Draw(_tab.CommitDetails.DiffLines);
    }

    // What the diff view does: the old diff leaves the screen, and each render shows the new one.
    private void Draw(IReadOnlyList<DiffLine>? lines)
    {
        var syntax = Assert.IsType<SyntaxDiffLines>(lines).Syntax;
        if (!ReferenceEquals(syntax, _drawn))
        {
            _drawn?.Hide();
            _drawn = syntax;
        }

        syntax.Show(0, 0);
    }

    private async Task DelayEndsAsync()
    {
        if (_service!.Pause is { IsEnabled: true })
        {
            Pause.Tick();
        }

        await _ui.WaitForObservedAsync();
    }

    // The key is up: the last diff waits for the pause to end, and then gets its colors.
    private async Task LastPressAsync()
    {
        var work = _ui.WaitForObservedAsync();
        while (!work.IsCompleted)
        {
            if (_service!.Pause is { IsEnabled: true })
            {
                Pause.Tick();
            }

            await Task.WhenAny(work, Task.Delay(10));
        }

        await work;
        Draw(_tab!.CommitDetails.DiffLines);
    }

    private void AssertWork(int requests, int gitCalls, int parses) =>
        Assert.Equal((requests, gitCalls, parses), (_counts.Loads, GitCalls, _counts.Parses));

    private string Commit(string content, params string[] paths)
    {
        foreach (var path in paths)
        {
            _repo.WriteFile(path, content);
        }

        _repo.Commit("Change");
        return _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
    }
}
