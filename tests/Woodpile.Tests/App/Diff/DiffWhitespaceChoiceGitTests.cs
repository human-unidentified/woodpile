using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

/// <summary>The ignore options together with a mode change and with a copied file.</summary>
[Trait("Category", "Integration")]
public sealed class DiffWhitespaceChoiceGitTests : IDisposable
{
    private const string Old = "one\ntwo\nthree\nfour\nfive\nsix\n";
    private const string OnlySpaces = "one  \ntwo\nthree\nfour\nfive\nsix\n";
    private const string Mixed = "one  \nTWO\nthree\nfour\nfive\nsix\n";

    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();
    private RepoTabViewModel? _tab;

    public DiffWhitespaceChoiceGitTests() =>
        SharedStart.CopyTo(_repo, nameof(DiffWhitespaceChoiceGitTests), repo =>
        {
            repo.Run("config", "core.autocrlf", "false");
            repo.Run("config", "core.filemode", "false");
        });

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
    }

    [Theory]
    [InlineData(false, DiffWhitespace.IgnoreAll)]
    [InlineData(true, DiffWhitespace.IgnoreAll)]
    [InlineData(false, DiffWhitespace.IgnoreLineEndings)]
    [InlineData(true, DiffWhitespace.IgnoreLineEndings)]
    public Task ModeChange_WithAnOption_RefusesHunksAndLines(bool staged, DiffWhitespace whitespace) => UiThread.Run(async () =>
    {
        ChangeModeAndContent(staged);
        var before = State();
        await SelectAsync("run.sh", staged);
        var exact = _tab!.CaptureShownDiff()!;
        Assert.NotEqual(exact.File.OldMode, exact.File.NewMode);

        _tab.DiffWhitespace = whitespace;
        await AssertRefusedAsync(exact, staged);
        await _ui.WaitForObservedAsync();

        _tab.SetWorkingDiffSelection([.. Enumerable.Range(0, _tab.ChangesDiffLines!.Count)]);
        var shown = _tab.CaptureShownDiff()!;
        Assert.True(shown.File.IgnoresWhitespace);
        Assert.False(_tab.CanApplySelectedLines);
        Assert.False(_tab.CanDiscardSelectedLines);
        Assert.Equal(PartialChangeOps.HiddenChangesReason, _tab.LineActionsBlockedReason);
        await AssertRefusedAsync(shown, staged);

        var operations = new PartialChangeOps(_repo.Runner);
        var group = PatchBuilder.WholeHunk(shown.File, 0);
        Assert.Throws<InvalidOperationException>(() => PatchBuilder.Build(shown.File, [group], staged));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.ApplyToIndexAsync(_repo.RepoPath, shown.File, [group], unstage: staged, cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.DiscardAsync(_repo.RepoPath, shown.File, [group], cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(before, State());
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ModeChange_AfterTheOptionIsOff_TakesTheExactLinesAndKeepsTheMode(bool staged) => UiThread.Run(async () =>
    {
        ChangeModeAndContent(staged);
        await SelectAsync("run.sh", staged, DiffWhitespace.IgnoreAll);

        _tab!.DiffWhitespace = DiffWhitespace.Exact;
        await _ui.WaitForObservedAsync();
        Assert.True(await _tab.ApplyHunkAsync(_tab.CaptureShownDiff()!, 0));

        Assert.StartsWith("100755 ", _repo.Run("ls-files", "-s", "run.sh").StandardOutput);
        Assert.Equal(staged ? Old : Mixed, _repo.Run("show", ":run.sh").StandardOutput);
    });

    [Fact]
    public Task StagedCopy_WithAnOption_ShowsTheSelectedFile() => UiThread.Run(async () =>
    {
        _repo.Run("config", "status.renames", "copies");
        _repo.WriteFile("a.txt", Old);
        _repo.Commit("Base");
        _repo.WriteFile("a.txt", Mixed);
        _repo.WriteFile("f.txt", OnlySpaces);
        _repo.Run("add", "a.txt", "f.txt");

        await SelectAsync("f.txt", staged: true, DiffWhitespace.IgnoreAll);

        Assert.Equal("a.txt", _tab!.StagedChanges.Single(change => change.Path == "f.txt").OldPath);
        Assert.Equal("f.txt", _tab.CaptureShownDiff()!.File.NewPath);
        Assert.DoesNotContain(_tab.ChangesDiffLines!, line => line.Text == "TWO");
    });

    private async Task AssertRefusedAsync(ShownDiff shown, bool staged)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _tab!.ApplyHunkAsync(shown, 0));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _tab!.ApplySelectedLinesAsync(shown));
        if (!staged)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => _tab!.DiscardHunkAsync(shown, 0));
            await Assert.ThrowsAsync<InvalidOperationException>(() => _tab!.DiscardSelectedLinesAsync(shown));
        }
    }

    private void ChangeModeAndContent(bool staged)
    {
        _repo.WriteFile("run.sh", Old);
        _repo.Run("add", "run.sh");
        if (!staged)
        {
            _repo.Run("update-index", "--chmod=+x", "run.sh");
        }

        _repo.Run("commit", "--quiet", "-m", "Base");
        _repo.WriteFile("run.sh", Mixed);
        if (staged)
        {
            _repo.Run("add", "run.sh");
            _repo.Run("update-index", "--chmod=+x", "run.sh");
        }
        else
        {
            // The new file on disk is not executable on any system, so git sees a mode change.
            _repo.Run("config", "core.filemode", "true");
        }
    }

    private string State() =>
        _repo.Run("ls-files", "-s").StandardOutput + File.ReadAllText(Path.Combine(_repo.RepoPath, "run.sh"));

    private async Task SelectAsync(string path, bool staged, DiffWhitespace whitespace = DiffWhitespace.Exact)
    {
        _tab = await TestTab.OpenAsync(_repo, _ui);
        _tab.DiffWhitespace = whitespace;
        _tab.ShowWorkspace(changes: true);
        await _tab.RefreshStatusAsync();
        var row = (staged ? _tab.StagedRows! : _tab.UnstagedRows!).OfType<ChangeFileRow>().Single(row => row.File.Path == path);
        _tab.SelectChangeRows(staged, [row], row);
        await _ui.WaitForObservedAsync();
        _tab.SetWorkingDiffSelection([.. Enumerable.Range(0, _tab.ChangesDiffLines!.Count)]);
    }
}
