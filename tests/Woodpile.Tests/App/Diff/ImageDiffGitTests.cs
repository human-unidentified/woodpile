using Woodpile.App.ViewModels;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

// The view models only carry the bytes, so any binary content stands for a picture here.
[Trait("Category", "Integration")]
public sealed class ImageDiffGitTests : IDisposable
{
    private static readonly byte[] Old = [0x89, 0x50, 0x4E, 0x47, 0, 1, 2];
    private static readonly byte[] New = [0x89, 0x50, 0x4E, 0x47, 0, 3, 4, 5];

    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();
    private RepoTabViewModel? _tab;

    public ImageDiffGitTests()
    {
        _repo.Run("config", "core.autocrlf", "false");
        Write("changed.png", Old);
        Write("gone.png", Old);
        Write("moved.png", [.. Old, 9]);
        _repo.WriteFile("text.txt", "base\n");
        _repo.Commit("Base");
    }

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
    }

    [Fact]
    public Task Changes_ShowBothVersionsOfAChangedImage_UntilATextFileIsSelected() => UiThread.Run(async () =>
    {
        Write("changed.png", New);
        _repo.WriteFile("text.txt", "changed\n");
        var tab = await OpenChangesAsync();

        await SelectAsync(tab, staged: false, "changed.png");

        var image = Assert.Single(tab.ChangesDiffImages!);
        Assert.Equal(Old, image.Before!.Content);
        Assert.Equal(New, image.After!.Content);
        Assert.Empty(tab.ChangesDiffLines!);
        Assert.False(tab.HasWorkingDiffHunks);

        // A refresh reads the new bytes of the file.
        Write("changed.png", [.. New, 6]);
        await tab.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();

        Assert.Equal([.. New, 6], Assert.Single(tab.ChangesDiffImages!).After!.Content);

        await SelectAsync(tab, staged: false, "text.txt");

        Assert.Null(tab.ChangesDiffImages);
        Assert.NotEmpty(tab.ChangesDiffLines!);
    });

    [Fact]
    public Task Changes_NewDeletedAndRenamedImages_ShowTheirVersions() => UiThread.Run(async () =>
    {
        Write("untracked.png", New);
        File.Delete(Path.Combine(_repo.RepoPath, "gone.png"));
        _repo.Run("mv", "moved.png", "renamed.png");
        Write("added.png", New);
        _repo.Run("add", "added.png");
        var tab = await OpenChangesAsync();

        await SelectAsync(tab, staged: false, "untracked.png");
        var untracked = Assert.Single(tab.ChangesDiffImages!);
        Assert.Null(untracked.Before);
        Assert.Equal(New, untracked.After!.Content);

        await SelectAsync(tab, staged: false, "gone.png");
        var deleted = Assert.Single(tab.ChangesDiffImages!);
        Assert.Equal(Old, deleted.Before!.Content);
        Assert.Null(deleted.After);

        await SelectAsync(tab, staged: true, "added.png");
        var added = Assert.Single(tab.ChangesDiffImages!);
        Assert.Null(added.Before);
        Assert.Equal(New, added.After!.Content);

        await SelectAsync(tab, staged: true, "renamed.png");
        var renamed = Assert.Single(tab.ChangesDiffImages!);
        Assert.Equal([.. Old, 9], renamed.Before!.Content);
        Assert.Equal([.. Old, 9], renamed.After!.Content);
        Assert.StartsWith("Renamed from moved.png", Assert.Single(tab.ChangesDiffLines!).Text);
    });

    [Fact]
    public Task Changes_ImageOverTheLimit_IsNotRead_AndAPointerStaysText() => UiThread.Run(async () =>
    {
        var large = new byte[ImagePreviewReader.MaxBytes + 1];
        Write("changed.png", large);
        Write("untracked.png", large);
        _repo.WriteFile("pointer.png", "version https://git-lfs.github.com/spec/v1\n");
        var tab = await OpenChangesAsync();

        await SelectAsync(tab, staged: false, "changed.png");
        var changed = Assert.Single(tab.ChangesDiffImages!);
        Assert.Null(changed.After!.Content);
        Assert.Equal(large.Length, changed.After.Size);
        Assert.Equal(Old, changed.Before!.Content);

        await SelectAsync(tab, staged: false, "untracked.png");
        Assert.Null(Assert.Single(tab.ChangesDiffImages!).After!.Content);

        await SelectAsync(tab, staged: false, "pointer.png");
        Assert.Null(tab.ChangesDiffImages);
        Assert.NotEmpty(tab.ChangesDiffLines!);

        // The same limit holds for a blob, whose size git gives before its content.
        _repo.Commit("Large");
        var blob = await ImagePreviewReader.ReadBlobAsync(
            _repo.Runner, _repo.RepoPath, "HEAD:changed.png", ImagePreviewReader.MaxBytes, CancellationToken.None);
        Assert.Null(blob.Content);
        Assert.Equal(large.Length, blob.Size);
    });

    [Fact]
    public Task Changes_SeveralFiles_ShowOnlySmallImagesAsPictures() => UiThread.Run(async () =>
    {
        Write("changed.png", New);
        Write("gone.png", new byte[ImagePreviewReader.MaxSmallBytes + 1]);
        Write("untracked.png", New);
        _repo.WriteFile("text.txt", "changed\n");
        var tab = await OpenChangesAsync();
        var rows = tab.UnstagedRows!.OfType<ChangeFileRow>().ToArray();

        tab.SelectChangeRows(false, rows, rows[0]);
        await _ui.WaitForObservedAsync();

        Assert.Equal(["changed.png", "untracked.png"], tab.ChangesDiffImages!.Select(image => image.Title));
        Assert.Contains(tab.ChangesDiffLines!, line => line.Text == ImagePreviewReader.NotSmallMessage);
        Assert.Contains(tab.ChangesDiffLines!, line => line.Text == "changed");
        Assert.DoesNotContain(tab.ChangesDiffLines!, line => line.Text is "changed.png" or "untracked.png");
    });

    [Fact]
    public Task CommitDetailsAndFileHistory_ShowTheImagesOfACommit() => UiThread.Run(async () =>
    {
        Write("changed.png", New);
        File.Delete(Path.Combine(_repo.RepoPath, "gone.png"));
        _repo.Run("mv", "moved.png", "renamed.png");
        _repo.Commit("Images");
        var sha = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var tab = _tab = await TestTab.OpenAsync(_repo, _ui);
        await tab.LoadHistoryAsync();
        await tab.SelectCommitByShaAsync(sha);
        await _ui.WaitForObservedAsync();
        var details = tab.CommitDetails;
        var files = details.CommitFileRows!.Cast<ITreeRow>().ToArray();

        details.SelectCommitRows(files);
        await _ui.WaitForObservedAsync();

        Assert.Equal(3, details.DiffImages!.Count);
        Assert.Empty(details.DiffLines!);

        details.SelectCommitRows([files.OfType<CommitFileRow>().Single(row => row.File.Path == "changed.png")]);
        await _ui.WaitForObservedAsync();

        var image = Assert.Single(details.DiffImages!);
        Assert.Null(image.Title);
        Assert.Equal(Old, image.Before!.Content);
        Assert.Equal(New, image.After!.Content);

        details.SelectCommitRows([files.OfType<CommitFileRow>().Single(row => row.File.Path == "renamed.png")]);
        await _ui.WaitForObservedAsync();

        Assert.Equal([.. Old, 9], Assert.Single(details.DiffImages!).After!.Content);

        await details.ShowCommitComparisonAsync((HistoryRow)tab.HistoryItems![1]!, (HistoryRow)tab.HistoryItems[0]!);
        await _ui.WaitForObservedAsync();
        details.SelectCommitRows([details.CommitFileRows!.OfType<CommitFileRow>().Single(row => row.File.Path == "changed.png")]);
        await _ui.WaitForObservedAsync();

        Assert.Equal(Old, Assert.Single(details.DiffImages!).Before!.Content);

        await tab.FileHistory.OpenAsync("changed.png");
        await tab.FileHistory.ShowSelectionAsync([tab.FileHistory.Entries[0]]);
        await _ui.WaitForObservedAsync();

        Assert.Equal(New, Assert.Single(tab.FileHistory.DiffImages!).After!.Content);
        Assert.Empty(tab.FileHistory.DiffLines!);
    });

    private void Write(string path, byte[] content) => File.WriteAllBytes(Path.Combine(_repo.RepoPath, path), content);

    private async Task<RepoTabViewModel> OpenChangesAsync()
    {
        var tab = _tab = await TestTab.OpenAsync(_repo, _ui);
        tab.ShowWorkspace(changes: true);
        await tab.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();
        return tab;
    }

    private async Task SelectAsync(RepoTabViewModel tab, bool staged, string path)
    {
        var rows = staged ? tab.StagedRows! : tab.UnstagedRows!;
        var row = rows.OfType<ChangeFileRow>().Single(row => row.File.Path == path);
        tab.SelectChangeRows(staged, [row], row);
        await _ui.WaitForObservedAsync();
    }
}
