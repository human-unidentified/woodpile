using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class LargeDiffGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();
    private RepoTabViewModel? _tab;

    public LargeDiffGitTests()
    {
        _repo.Run("config", "core.autocrlf", "false");
        _repo.WriteFile("big.txt", "base\n");
        _repo.WriteFile("small.txt", "base\n");
        _repo.Commit("Base");
        _repo.WriteFile("big.txt", LargeText());
        _repo.WriteFile("small.txt", "changed\n");
    }

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
    }

    [Fact]
    public Task Changes_LargeFile_ShowsOnlyTheNoticeUntilShowAnyway() => UiThread.Run(async () =>
    {
        var tab = await OpenChangesAsync();
        await SelectAsync(tab, "big.txt");

        Assert.Empty(tab.ChangesDiffLines!);
        Assert.Equal(LargeDiffState.Message, tab.LargeChangesDiff.Notice);
        Assert.False(tab.HasWorkingDiffHunks);
        Assert.Null(tab.CaptureShownDiff());

        tab.LargeChangesDiff.ShowAnywayCommand.Execute(null);
        await _ui.WaitForObservedAsync();

        Assert.Null(tab.LargeChangesDiff.Notice);
        Assert.True(tab.HasWorkingDiffHunks);
        Assert.Contains(tab.ChangesDiffLines!, line => line.Kind == DiffLineKind.Added);

        // A refresh reads the same file again and keeps the full diff.
        File.AppendAllText(Path.Combine(_repo.RepoPath, "big.txt"), "last\n");
        await tab.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();

        Assert.Null(tab.LargeChangesDiff.Notice);
        Assert.Contains(tab.ChangesDiffLines!, line => line.Text == "last");

        await SelectAsync(tab, "small.txt");
        await SelectAsync(tab, "big.txt");

        Assert.Equal(LargeDiffState.Message, tab.LargeChangesDiff.Notice);
    });

    [Fact]
    public Task Changes_SeveralFiles_ShowTheOtherFiles() => UiThread.Run(async () =>
    {
        var tab = await OpenChangesAsync();
        var rows = tab.UnstagedRows!.OfType<ChangeFileRow>().ToArray();
        tab.SelectChangeRows(false, rows, rows[0]);
        await _ui.WaitForObservedAsync();

        Assert.Contains(tab.ChangesDiffLines!, LargeDiffState.IsLargeLine);
        Assert.Contains(tab.ChangesDiffLines!, line => line.Text == "changed");
        Assert.Equal(LargeDiffState.SomeMessage, tab.LargeChangesDiff.Notice);

        tab.LargeChangesDiff.ShowAnywayCommand.Execute(null);
        await _ui.WaitForObservedAsync();

        Assert.DoesNotContain(tab.ChangesDiffLines!, LargeDiffState.IsLargeLine);
        Assert.Null(tab.LargeChangesDiff.Notice);
    });

    [Fact]
    public Task CommitAndFileHistory_OfferShowAnyway() => UiThread.Run(async () =>
    {
        _repo.Commit("Change both");
        var sha = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var tab = _tab = await TestTab.OpenAsync(_repo, _ui);
        await tab.LoadHistoryAsync();
        await tab.SelectCommitByShaAsync(sha);
        await _ui.WaitForObservedAsync();
        var details = tab.CommitDetails;

        // big.txt is the first file, so the read of both files stops before small.txt.
        details.SelectCommitRows(details.CommitFileRows!.Cast<ITreeRow>().ToArray());
        await _ui.WaitForObservedAsync();

        Assert.Contains(details.DiffLines!, LargeDiffState.IsLargeLine);
        Assert.Contains(details.DiffLines!, line => line.Text == "changed");
        Assert.Equal(LargeDiffState.SomeMessage, details.LargeDiff.Notice);

        details.SelectCommitRows([details.CommitFileRows!.Cast<ITreeRow>().First()]);
        await _ui.WaitForObservedAsync();

        Assert.Empty(details.DiffLines!);
        Assert.Equal(LargeDiffState.Message, details.LargeDiff.Notice);

        details.LargeDiff.ShowAnywayCommand.Execute(null);
        await _ui.WaitForObservedAsync();

        Assert.Null(details.LargeDiff.Notice);
        Assert.Contains(details.DiffLines!, line => line.Kind == DiffLineKind.Added);

        await tab.FileHistory.OpenAsync("big.txt");
        await tab.FileHistory.ShowSelectionAsync([tab.FileHistory.Entries[0]]);
        await _ui.WaitForObservedAsync();

        Assert.Empty(tab.FileHistory.DiffLines!);
        Assert.Equal(LargeDiffState.Message, tab.FileHistory.LargeDiff.Notice);

        tab.FileHistory.LargeDiff.ShowAnywayCommand.Execute(null);
        await _ui.WaitForObservedAsync();

        Assert.Null(tab.FileHistory.LargeDiff.Notice);
        Assert.Contains(tab.FileHistory.DiffLines!, line => line.Kind == DiffLineKind.Added);
    });

    // Lines under the line limit of the history readers, and a patch over the file limit.
    private static string LargeText() =>
        string.Concat(Enumerable.Repeat(new string('x', 1000) + "\n", 4500));

    private async Task<RepoTabViewModel> OpenChangesAsync()
    {
        var tab = _tab = await TestTab.OpenAsync(_repo, _ui);
        tab.ShowWorkspace(changes: true);
        await tab.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();
        return tab;
    }

    private async Task SelectAsync(RepoTabViewModel tab, string path)
    {
        var row = tab.UnstagedRows!.OfType<ChangeFileRow>().Single(row => row.File.Path == path);
        tab.SelectChangeRows(false, [row], row);
        await _ui.WaitForObservedAsync();
    }
}
