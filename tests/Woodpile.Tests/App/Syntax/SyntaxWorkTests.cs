using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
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
    private InlineUiTimer? _delay;
    private DiffSyntax? _drawn;

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
    }

    // Only the color loader asks git for a batch check or a blob in these flows.
    private int GitCalls => _log.Entries.Count(entry => entry.Arguments.Contains("cat-file"));

    [Fact]
    public async Task WorkingDiff_IsReadAndParsedOnce()
    {
        Commit("int before = 1;\n", "a.cs");
        Commit("int other = 1;\n", "b.cs");
        _repo.WriteFile("a.cs", "int a = 2;\n");
        _repo.WriteFile("b.cs", "int b = 2;\n");
        await OpenChangesAsync();

        await SelectChangeAsync("a.cs");
        await DelayEndsAsync();

        // One batch check and one blob. The new side is the file on disk.
        AssertWork(requests: 1, gitCalls: 2, parses: 2);
        Draw(_tab!.ChangesDiffLines);
        Assert.False(_delay!.IsEnabled);

        await SelectChangeAsync("b.cs");
        await DelayEndsAsync();
        AssertWork(requests: 2, gitCalls: 4, parses: 4);

        await SelectChangeAsync("a.cs");
        await DelayEndsAsync();
        AssertWork(requests: 3, gitCalls: 4, parses: 4);
        Assert.Equal(_counts.ExpectedColorMappings, _counts.ColorMappings);
    }

    [Fact]
    public async Task CommitDiff_IsReadAndParsedOnce()
    {
        Commit("int before = 1;\n", "a.cs");
        var first = Commit("int first = 1;\n", "a.cs");
        var second = Commit("int second = 1;\n", "a.cs");
        _tab = await OpenAsync();
        await _tab.LoadHistoryAsync();

        await SelectCommitAsync(first);
        await DelayEndsAsync();

        // One batch check and two blobs.
        AssertWork(requests: 1, gitCalls: 3, parses: 2);

        await SelectCommitAsync(second);
        await DelayEndsAsync();
        // The blob of the first commit is the old side here, and it is cached.
        AssertWork(requests: 2, gitCalls: 5, parses: 3);

        await SelectCommitAsync(first);
        await DelayEndsAsync();
        await _tab.RefreshInfoAsync();
        await _ui.WaitForObservedAsync();
        Draw(_tab.DiffLines);
        await DelayEndsAsync();

        Assert.Equal((5, 3), (GitCalls, _counts.Parses));
        Assert.Equal(_counts.ExpectedColorMappings, _counts.ColorMappings);
    }

    [Fact]
    public async Task Refresh_WithNoChangeOfTheShownFile_AsksForNothing()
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
        Assert.False(_delay!.IsEnabled);
        AssertWork(requests: 1, gitCalls: 2, parses: 2);
    }

    [Fact]
    public async Task UntrackedFile_IsParsedOnce()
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
        Assert.False(_delay!.IsEnabled);
        AssertWork(requests: 1, gitCalls: 0, parses: 1);

        await SelectChangeAsync("other.cs");
        await DelayEndsAsync();
        await SelectChangeAsync("new.cs");
        await DelayEndsAsync();

        AssertWork(requests: 3, gitCalls: 0, parses: 2);
    }

    [Fact]
    public async Task SelectionAndRefresh_BeforeTheDelayEnds_MakeOneRequest()
    {
        _repo.WriteFile("new.cs", "int fresh = 1;\n");
        await OpenChangesAsync();

        await SelectChangeAsync("new.cs");
        await _tab!.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();
        Draw(_tab.ChangesDiffLines);
        await DelayEndsAsync();

        AssertWork(requests: 1, gitCalls: 0, parses: 1);
    }

    [Fact]
    public async Task HeldDownKey_OverFortyCommits_ParsesTheFirstAndTheLast()
    {
        Commit("int before = 1;\n", "a.cs");
        var commits = Enumerable.Range(1, 41).Select(i => Commit($"int value = {i};\n", "a.cs")).Reverse().ToArray();
        _tab = await OpenAsync();
        await _tab.LoadHistoryAsync();

        await SelectCommitAsync(commits[0]);
        await DelayEndsAsync();
        foreach (var commit in commits.Skip(1))
        {
            await SelectCommitAsync(commit);
        }

        await DelayEndsAsync();

        AssertWork(requests: 2, gitCalls: 6, parses: 4);
    }

    [Fact]
    public async Task BlobOverTheSizeLimit_IsAskedOnce()
    {
        _counts = new SyntaxCounts(maxFileBytes: 8);
        Commit("int before = 1;\n", "a.cs");
        var first = Commit("int first = 1;\n", "a.cs");
        var second = Commit("int second = 1;\n", "a.cs");
        _tab = await OpenAsync();
        await _tab.LoadHistoryAsync();

        await SelectCommitAsync(first);
        await DelayEndsAsync();
        await SelectCommitAsync(second);
        await DelayEndsAsync();
        var calls = GitCalls;
        await SelectCommitAsync(first);
        await DelayEndsAsync();

        Assert.Equal((calls, 0), (GitCalls, _counts.Parses));
    }

    private Task<RepoTabViewModel> OpenAsync() => TestTab.OpenAsync(
        _repo,
        _ui,
        new SyntaxService(_ui, _counts, _ => { }),
        new GitRunner(_repo.Runner.ExecutablePath, _log));

    private async Task OpenChangesAsync()
    {
        _tab = await OpenAsync();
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
        Draw(_tab.DiffLines);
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

        // The service makes its timer at the first request. The tab has timers with the same interval.
        var timers = _ui.Timers.Count;
        syntax.Show(0, 0);
        if (_delay is null && _ui.Timers.Count > timers)
        {
            _delay = _ui.Timers[^1];
        }
    }

    private async Task DelayEndsAsync()
    {
        if (_delay!.IsEnabled)
        {
            _delay.Tick();
        }

        await _ui.WaitForObservedAsync();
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
