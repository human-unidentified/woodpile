using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Platform.Shell;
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
    public Task EditedAfterThePaneShowedIt_GivesOneNotice_AndShowsTheNewText(string path) => UiThread.Run(async () =>
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("Add a file");
        _repo.WriteFile("a.txt", "two\n");
        _repo.WriteFile("new.txt", "new\n");
        using var tab = await TestTab.OpenAsync(_repo, _ui);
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
    });

    [Fact]
    public Task TrackedBinaryEditedAfterThePaneShowedIt_GivesTheSizeNotice_AndF5ClearsIt() => UiThread.Run(async () =>
    {
        WriteBinary("a.bin", 1);
        _repo.Commit("Add a binary file");
        WriteBinary("a.bin", 2);
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        await tab.RefreshStatusAsync();
        var row = tab.UnstagedRows!.OfType<ChangeFileRow>().Single(row => row.File.Path == "a.bin");
        tab.SelectChangeRows(isStaged: false, [row], row);
        await _ui.WaitForObservedAsync();
        Assert.Null(await tab.ReadDiscardNoticeAsync(tab.SelectedChanges));

        // Same size: the pane line stays the same, only the content changes.
        WriteBinary("a.bin", 3);
        var notice = await tab.ReadDiscardNoticeAsync(tab.SelectedChanges);
        await _ui.WaitForObservedAsync();

        Assert.Equal("a.bin changed after you looked at it. The diff does not show the new content.", notice);

        await tab.RefreshByUserAsync();
        await _ui.WaitForObservedAsync();
        Assert.Null(await tab.ReadDiscardNoticeAsync(tab.SelectedChanges));

        void WriteBinary(string path, byte value) =>
            File.WriteAllBytes(Path.Combine(_repo.RepoPath, path), [0, value, value, value, value, value]);
    });

    [Theory]
    [InlineData("new.bin")]
    [InlineData("big.txt")]
    [InlineData("new.txt")]
    public Task NewFileEditedAfterThePaneShowedIt_GivesTheNoticeAfterARefresh(string path) => UiThread.Run(async () =>
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("Add a file");
        WriteNew(path, version: 1);
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        await tab.RefreshStatusAsync();
        var row = tab.UnstagedRows!.OfType<ChangeFileRow>().Single(row => row.File.Path == path);
        tab.SelectChangeRows(isStaged: false, [row], row);
        await _ui.WaitForObservedAsync();
        Assert.Null(await tab.ReadDiscardNoticeAsync(tab.SelectedChanges));

        WriteNew(path, version: 2);
        await tab.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();

        var expected = path == "new.txt"
            ? $"{path} changed after you looked at it. The diff now shows the new content, but not the line ending changes."
            : $"{path} changed after you looked at it. The diff does not show the new content.";
        Assert.Equal(expected, await tab.ReadDiscardNoticeAsync(tab.SelectedChanges));

        void WriteNew(string name, int version)
        {
            var fullPath = Path.Combine(_repo.RepoPath, name);
            if (name == "new.bin")
            {
                var value = (byte)version;
                File.WriteAllBytes(fullPath, [0, value, value, value, value, value]);
            }
            else if (name == "big.txt")
            {
                File.WriteAllText(fullPath, new string((char)('a' + version), 1024 * 1024 + 1) + "\n");
            }
            else if (version == 1)
            {
                File.WriteAllText(fullPath, "one\r\ntwo\r\n");
            }
            else
            {
                File.WriteAllText(fullPath, "one\ntwo\n");
            }
        }
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task ConflictedFile_KeepsTheShownState_AloneOrWithOtherFiles(int files) => UiThread.Run(async () =>
    {
        _repo.Run("config", "core.autocrlf", "false");
        _repo.WriteFile("a.txt", "base\n");
        _repo.Commit("Base");
        _repo.Run("switch", "--quiet", "-c", "other");
        _repo.WriteFile("a.txt", "theirs\n");
        _repo.Commit("Theirs");
        _repo.Run("switch", "--quiet", "main");
        _repo.WriteFile("a.txt", "ours\n");
        _repo.Commit("Ours");
        Assert.Throws<GitException>(() => _repo.Run("merge", "other"));
        _repo.WriteFile("new.txt", "new\n");
        _repo.WriteFile("a.txt", "one\r\ntwo\r\n");
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        await tab.RefreshStatusAsync();
        var rows = tab.UnstagedRows!.OfType<ChangeFileRow>()
            .OrderBy(row => row.File.Path, StringComparer.Ordinal)
            .Take(files)
            .ToList<ITreeRow>();
        tab.SelectChangeRows(isStaged: false, rows, added: null);
        await _ui.WaitForObservedAsync();

        _repo.WriteFile("a.txt", "one\ntwo\n");
        var notice = await tab.ReadDiscardNoticeAsync([.. tab.UnstagedChanges.Where(change => change.Path == "a.txt")]);
        await _ui.WaitForObservedAsync();

        Assert.Equal(
            "a.txt changed after you looked at it. The diff now shows the new content, but not the line ending changes.",
            notice);
    });

    // The filler keeps the hidden change outside the shown hunk.
    [Theory]
    [InlineData("ONE\n", 1)]
    [InlineData("ONE\n", 2)]
    [InlineData("one  \n", 1)]
    [InlineData("one  \n", 2)]
    public Task HiddenWhitespaceEdit_GivesTheNotice_AlsoAfterARefresh_AndKeepsTheLines(string firstLine, int files) => UiThread.Run(async () =>
    {
        const string filler = "2\n3\n4\n5\n6\n7\n8\n9\n";
        _repo.Run("config", "core.autocrlf", "false");
        _repo.WriteFile("a.txt", $"one\n{filler}last\n");
        _repo.WriteFile("b.txt", "one\n");
        _repo.Commit("Add files");
        _repo.WriteFile("a.txt", $"{firstLine}{filler}last\n");
        _repo.WriteFile("b.txt", "two\n");
        using var tab = await TestTab.OpenAsync(_repo, _ui);
        tab.DiffWhitespace = DiffWhitespace.IgnoreAll;
        await tab.RefreshStatusAsync();
        tab.SelectChangeRows(isStaged: false, [.. tab.UnstagedRows!.Cast<ITreeRow>().Take(files)], added: null);
        await _ui.WaitForObservedAsync();
        var lines = tab.ChangesDiffLines;
        var replaced = 0;
        tab.PropertyChanged += (_, args) => replaced += args.PropertyName == nameof(RepoTabViewModel.ChangesDiffLines) ? 1 : 0;

        // Only the time changes, so there is nothing to tell.
        File.SetLastWriteTimeUtc(Path.Combine(_repo.RepoPath, "a.txt"), DateTime.UtcNow.AddMinutes(-5));
        await RefreshAsync();
        Assert.Null(await tab.ReadDiscardNoticeAsync(tab.SelectedChanges));

        _repo.WriteFile("a.txt", $"{firstLine}{filler}last  \n");
        await RefreshAsync();
        await RefreshAsync();
        if (files == 2)
        {
            // The other file loads again, and this one gives its lines from before.
            File.SetLastWriteTimeUtc(Path.Combine(_repo.RepoPath, "b.txt"), DateTime.UtcNow.AddMinutes(-5));
            await RefreshAsync();
        }

        Assert.Equal(
            "a.txt changed after you looked at it. The diff now shows the new content, but not the whitespace changes.",
            await tab.ReadDiscardNoticeAsync(tab.SelectedChanges));
        await _ui.WaitForObservedAsync();
        Assert.Same(lines, tab.ChangesDiffLines);
        Assert.Equal(0, replaced);

        _repo.WriteFile("a.txt", $"{firstLine}{filler}last\n");
        await RefreshAsync();
        Assert.Null(await tab.ReadDiscardNoticeAsync(tab.SelectedChanges));

        async Task RefreshAsync()
        {
            await tab.RefreshStatusAsync();
            await _ui.WaitForObservedAsync();
        }
    });

    [Theory]
    [InlineData("new.txt", false)]
    [InlineData("folder/", false)]
    [InlineData("new.txt", true)]
    public Task NewFileSavedWhileTheQuestionIsOpen_IsNotDiscarded(string row, bool intentToAdd) => UiThread.Run(async () =>
    {
        var path = row == "folder/" ? "folder/new.txt" : row;
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("Add a file");
        _repo.WriteFile(path, "v2\n");
        if (intentToAdd)
        {
            _repo.Run("add", "-N", path);
        }

        var bin = new Bin();
        using var tab = await TestTab.OpenAsync(_repo, _ui, shell: bin);
        await tab.RefreshStatusAsync();
        var items = tab.UnstagedChanges.Where(change => change.Path == row).ToList();
        var selection = await DiscardTargets.ForSelectionAsync(items, folder => tab.Session.ReadUntrackedFilesAsync(folder));
        var shown = await tab.ReadStampsAsync(selection, items);

        _repo.WriteFile(path, "version 3\n");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => tab.DiscardChangesAsync(selection, shown, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(
            $"Nothing was discarded. '{path}' changed while the question was open. If a program still writes to it, stop that program, then discard again.",
            error.Message);
        Assert.Empty(bin.Deleted);

        await tab.DiscardChangesAsync(selection, await tab.ReadStampsAsync(selection, items));
        Assert.Equal([Path.GetFileName(path)], bin.Deleted);
    });

    // It only takes notes. A test never uses the bin of the system.
    private sealed class Bin : IPlatformShell
    {
        public List<string> Deleted { get; } = [];

        public void OpenFolder(string path) { }

        public void OpenFile(string path) { }

        public void OpenUrl(string url) { }

        public void OpenInEditor(string? command, string path) { }

        public void OpenTerminal(string path, string? command = null) { }

        public void DeleteToRecycleBin(string path) => Deleted.Add(Path.GetFileName(path));

        public void AllowSetForegroundWindow(int processId) { }
    }
}
