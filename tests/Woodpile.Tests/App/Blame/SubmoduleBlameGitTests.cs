using Woodpile.App.ViewModels;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class SubmoduleBlameGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public Task CommitAndChangedFiles_OfASubmodule_HaveNoBlameTarget() => UiThread.Run(async () =>
    {
        var link = AddSubmodule();
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        await tab.RefreshStatusAsync();
        Assert.Null(RepoTabViewModel.BlameTargetFor(Assert.Single(tab.StagedChanges)));

        _repo.Run("commit", "--quiet", "-m", "Add submodule");
        await AssertNoCommitBlameAsync(tab);

        _repo.Run("update-index", "--force-remove", "sub");
        _repo.Run("commit", "--quiet", "-m", "Remove submodule " + link);
        await AssertNoCommitBlameAsync(tab);
    });

    private async Task AssertNoCommitBlameAsync(RepoTabViewModel tab)
    {
        var sha = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        await tab.LoadHistoryAsync();
        await tab.SelectCommitByShaAsync(sha);
        await _ui.WaitForObservedAsync();
        Assert.Null(tab.BlameTargetFor(tab.CommitDetails.SelectedCommitFile!));
    }

    [Fact]
    public Task FileHistory_OfASubmodule_HasNoBlameTarget() => UiThread.Run(async () =>
    {
        AddSubmodule();
        _repo.Run("commit", "--quiet", "-m", "Add submodule");
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        var history = tab.FileHistory;

        await history.OpenAsync("a.txt");
        await history.SetSelectionAsync([history.Entries[0]]);
        await _ui.WaitForObservedAsync();
        Assert.True(history.CanBlame);
        Assert.NotNull(await history.ReadBlameTargetAsync());

        await history.OpenAsync("sub");
        await history.SetSelectionAsync([history.Entries[0]]);
        await _ui.WaitForObservedAsync();
        Assert.False(history.CanBlame);
        Assert.Null(await history.ReadBlameTargetAsync());

        _repo.Run("update-index", "--force-remove", "sub");
        _repo.Run("commit", "--quiet", "-m", "Remove submodule");
        await history.OpenAsync("sub");
        await history.SetSelectionAsync([history.Entries[0]]);
        await _ui.WaitForObservedAsync();
        Assert.Null(await history.ReadBlameTargetAsync());
    });

    private string AddSubmodule()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("Base");
        var link = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        Directory.CreateDirectory(Path.Combine(_repo.RepoPath, "sub"));
        _repo.Run("update-index", "--add", "--cacheinfo", "160000", link, "sub");
        return link;
    }
}
