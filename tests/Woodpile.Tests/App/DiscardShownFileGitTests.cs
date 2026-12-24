using Woodpile.App.ViewModels;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

/// <summary>The question of a whole-file discard says when the disk has another content than the pane showed.</summary>
[Trait("Category", "Integration")]
public sealed class DiscardShownFileGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();

    public void Dispose() => _repo.Dispose();

    [Theory]
    [InlineData("a.txt")]
    [InlineData("new.txt")]
    public async Task EditedAfterThePaneShowedIt_GivesOneNotice_AndShowsTheNewText(string path)
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("Add a file");
        _repo.WriteFile("a.txt", "two\n");
        _repo.WriteFile("new.txt", "new\n");
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        tab.SetRefreshMode(RefreshMode.Paused);
        await tab.RefreshStatusAsync();
        var row = tab.UnstagedRows!.OfType<ChangeFileRow>().Single(row => row.File.Path == path);
        tab.SelectChangeRows(isStaged: false, [row], row);
        await _ui.WaitForObservedAsync();
        Assert.Null(await tab.ReadDiscardNoticeAsync(tab.SelectedChanges));

        // No refresh comes: the click is faster.
        _repo.WriteFile(path, "important work\n");
        var notice = await tab.ReadDiscardNoticeAsync(tab.SelectedChanges);
        await _ui.WaitForObservedAsync();

        Assert.Equal($"{path} changed after you looked at it. The diff now shows the new content.", notice);
        Assert.Contains(tab.ChangesDiffLines!, line => line.Text == "important work");
        Assert.Null(await tab.ReadDiscardNoticeAsync(tab.SelectedChanges));
    }
}
