using Woodpile.App.ViewModels;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class FileHistoryViewModelGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task Selection_ComparesTwoCommits_AndCloseClearsTheModel()
    {
        foreach (var text in new[] { "one", "two", "three" })
        {
            _repo.WriteFile("a.txt", text + "\n");
            _repo.Commit(text);
        }

        using var tab = await TestTab.OpenAsync(_repo, _ui);
        var history = tab.FileHistory;

        // The window shows and hides the overlay on this notification of the tab.
        var shown = new List<bool>();
        tab.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RepoTabViewModel.IsFileHistoryView))
            {
                shown.Add(tab.IsFileHistoryView);
            }
        };
        await history.OpenAsync("a.txt");
        Assert.Equal([true], shown);
        Assert.True(tab.IsFileHistoryView);
        Assert.Equal("History: a.txt", history.Header);
        Assert.Equal("3 commits", history.Summary);

        await history.ShowSelectionAsync([history.Entries[0], history.Entries[2]]);
        Assert.Equal($"{history.Entries[2].ShortSha} to {history.Entries[0].ShortSha}", history.DiffHeader);
        Assert.Contains(history.DiffLines!, line => line.Text == "one");
        Assert.Contains(history.DiffLines!, line => line.Text == "three");

        await history.ShowSelectionAsync(history.Entries);
        Assert.Equal("Select one commit for diff or two commits to compare", history.DiffHeader);
        Assert.Null(history.DiffLines);

        history.Close();
        Assert.Equal([true, false], shown);
        Assert.False(tab.IsFileHistoryView);
        Assert.Empty(history.Entries);
        Assert.Null(history.SelectedEntry);
        Assert.Equal("Select a commit", history.DiffHeader);
    }
}
