using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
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
    public Task Selection_ComparesTwoCommits_AndCloseClearsTheModel() => UiThread.Run(async () =>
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
    });

    [Fact]
    public Task Open_Submodule_KeepsItsKind() => UiThread.Run(async () =>
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        using var tab = await TestTab.OpenAsync(_repo, _ui);

        await tab.FileHistory.OpenAsync("a.txt", isSubmodule: true);

        Assert.Equal(TreeEntryKind.Submodule, tab.FileHistory.CurrentKind);
    });

    [Fact]
    public async Task RenameHistory_UsesBoundedDiffWithOldAndNewPaths()
    {
        _repo.WriteFile("old.txt", "one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        _repo.Commit("Add old");
        _repo.Run("mv", "old.txt", "new.txt");
        _repo.WriteFile("new.txt", "one\ntwo\nthree\nfour\nfive\nsix\nchanged\n");
        _repo.Commit("Rename and edit");
        using var history = await OpenQueryHistoryAsync(new PathHistoryQuery("HEAD", "new.txt", IsFolder: false));

        Assert.Equal(2, history.Entries.Count);
        var renameEntry = history.Entries.Single(entry => entry.OldPath == "old.txt" && entry.Path == "new.txt");
        await history.SetSelectionAsync([renameEntry]);

        var lines = history.DiffLines!;
        Assert.Contains(lines, line => line.Kind == DiffLineKind.FileHeader && line.Text == "old.txt → new.txt");
        Assert.Contains(lines, line => line.Kind == DiffLineKind.Added && line.Text == "changed");
        Assert.DoesNotContain(lines, line => line.Text is "No changes." or "No changes for this file.");
        Assert.Null(history.DiffHiddenNotice);
    }

    [Fact]
    public async Task FolderAndRootHistory_KeepWhitespaceOnlyFileVisible_WithHiddenLine()
    {
        _repo.WriteFile("dir/hidden.txt", "one\n");
        _repo.WriteFile("dir/visible.txt", "one\ntwo\n");
        _repo.Commit("Base");
        _repo.WriteFile("dir/hidden.txt", "one \n");
        _repo.WriteFile("dir/visible.txt", "one\nTWO\n");
        _repo.Commit("Change both");
        using var folder = await OpenQueryHistoryAsync(new PathHistoryQuery("HEAD", "dir", IsFolder: true));
        folder.Whitespace = DiffWhitespace.IgnoreAll;

        await folder.SetSelectionAsync([folder.Entries[0]]);

        var lines = folder.DiffLines!;
        var headers = lines.Where(line => line.Kind == DiffLineKind.FileHeader).Select(line => line.Text).ToArray();
        Assert.Contains("dir/hidden.txt", headers);
        Assert.Contains("dir/visible.txt", headers);
        Assert.Contains(lines, WhitespaceDiff.IsHiddenLine);
        Assert.Equal(WhitespaceDiff.SomeHiddenNotice, folder.DiffHiddenNotice);
        Assert.Contains(lines, line => line.Kind == DiffLineKind.Added && line.Text == "TWO");

        folder.Whitespace = DiffWhitespace.Exact;
        await _ui.WaitForObservedAsync();
        Assert.Null(folder.DiffHiddenNotice);
        Assert.DoesNotContain(folder.DiffLines!, WhitespaceDiff.IsHiddenLine);
        Assert.Contains(folder.DiffLines!, line => line.Kind == DiffLineKind.Added && line.Text == "one ");

        using var root = await OpenQueryHistoryAsync(new PathHistoryQuery("HEAD", string.Empty, IsFolder: true));
        root.Whitespace = DiffWhitespace.IgnoreAll;
        await root.SetSelectionAsync([root.Entries[0]]);
        Assert.Contains(root.DiffLines!, line => line.Kind == DiffLineKind.FileHeader && line.Text == "dir/hidden.txt");
        Assert.Contains(root.DiffLines!, line => line.Kind == DiffLineKind.FileHeader && line.Text == "dir/visible.txt");
        Assert.Contains(root.DiffLines!, WhitespaceDiff.IsHiddenLine);
    }

    [Fact]
    public async Task Comparison_AcrossRenameAndRewrite_ShowsDeletedAndAddedBlocks()
    {
        _repo.WriteFile("old.txt", "alpha\nbravo\ncharlie\ndelta\necho\nfoxtrot\ngolf\nhotel\nindia\njuliet\n");
        _repo.Commit("Old file");
        _repo.Run("mv", "old.txt", "new.txt");
        _repo.WriteFile("new.txt", "one\ntwo\nthree\nfour\nfive\nsix\nseven\neight\nnine\nten\n");
        _repo.Commit("Rewrite as new");
        using var history = await OpenQueryHistoryAsync(new PathHistoryQuery("HEAD", string.Empty, IsFolder: true));
        Assert.Equal(2, history.Entries.Count);

        await history.SetSelectionAsync([history.Entries[0], history.Entries[1]]);

        var lines = history.DiffLines!;
        var headers = lines.Where(line => line.Kind == DiffLineKind.FileHeader).Select(line => line.Text).ToArray();
        Assert.Contains("old.txt", headers);
        Assert.Contains("new.txt", headers);
        Assert.Contains(lines, line => line.Kind == DiffLineKind.Removed && line.Text == "alpha");
        Assert.Contains(lines, line => line.Kind == DiffLineKind.Added && line.Text == "one");
    }

    [Fact]
    public async Task Comparison_RegularFileToSymlink_KeepsBothSides()
    {
        _repo.WriteFile("link", "regular content\n");
        _repo.Commit("Regular file");
        _repo.WriteFile("target.txt", "target/path\n");
        var blob = _repo.Run("hash-object", "-w", "target.txt").StandardOutput.Trim();
        _repo.Run("update-index", "--add", "--cacheinfo", $"120000,{blob},link");
        _repo.Run("commit", "--quiet", "-m", "Symlink");
        using var history = await OpenQueryHistoryAsync(new PathHistoryQuery("HEAD", string.Empty, IsFolder: true));
        Assert.Equal(2, history.Entries.Count);

        await history.SetSelectionAsync([history.Entries[0], history.Entries[1]]);

        var lines = history.DiffLines!;
        Assert.Contains(lines, line => line.Kind == DiffLineKind.FileHeader && line.Text == "link");
        Assert.Contains(lines, line => line.Kind == DiffLineKind.Removed && line.Text == "regular content");
        Assert.Contains(lines, line => line.Kind == DiffLineKind.Added && line.Text == "target/path");
    }

    [Fact]
    public async Task HistoryDiff_LineCapExceeded_ShowsLimitMessageWithoutPartialLines()
    {
        _repo.Run("config", "core.autocrlf", "false");
        _repo.WriteFile("big.txt", "start\n");
        _repo.Commit("Base");
        _repo.WriteFile("big.txt", new string('x', 300_000) + "\n");
        _repo.Commit("Big line");
        using var history = await OpenQueryHistoryAsync(new PathHistoryQuery("HEAD", "big.txt", IsFolder: false));

        await history.SetSelectionAsync([history.Entries[0]]);

        Assert.Equal("Diff is too large to display.", history.DiffHeader);
        Assert.Empty(history.DiffLines!);
        Assert.Null(history.DiffHiddenNotice);
        Assert.False(history.IsDiffOutdated);
    }

    private async Task<FileHistoryViewModel> OpenQueryHistoryAsync(PathHistoryQuery query)
    {
        var session = await RepoSession.OpenAsync(_repo.Runner, _repo.RepoPath);
        var history = new FileHistoryViewModel(
            session,
            _ui,
            syntax: null,
            fileLog: null,
            isCovered: () => false,
            historySource: null);
        await history.OpenAsync(query);
        return history;
    }
}
