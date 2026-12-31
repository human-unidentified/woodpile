using System.Diagnostics;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class DiscardCopyFlowGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-copy-flow-").FullName;
    private readonly FakeDialogs _dialogs = new();
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public async Task Open_ShowsTheCopyOfTheTab()
    {
        await OpenAsync("newer");

        Assert.True(_tab.DiscardCopies.HasCopies);
        Assert.Equal("1 discard copy", _tab.DiscardCopies.ButtonText);
        _dialogs.Answer(null);

        await _main.DiscardCopies.OpenAsync(_tab);

        var request = Assert.IsType<DiscardCopiesDialogRequest>(Assert.Single(_dialogs.Shown));
        Assert.Equal("a.txt", Assert.Single(request.Copies).RelativePath);
        Assert.Equal([DiscardCopyState.Different], request.States);
        Assert.Equal("newer", Read("a.txt"));
        Assert.True(_tab.DiscardCopies.HasCopies);
    }

    [Fact]
    public async Task Compare_ShowsBothSidesAndComesBackToTheList()
    {
        await OpenAsync("newer\n");
        AnswerWith(DiscardCopyActionKind.Compare);
        _dialogs.Answer(FakeDialogs.Close);
        _dialogs.Answer(null);

        await _main.DiscardCopies.OpenAsync(_tab);

        var preview = Assert.IsType<DiffPreviewDialogRequest>(_dialogs.Shown[1]);
        Assert.Contains(preview.Lines, line => line.Kind == DiffLineKind.Removed && line.Text == "newer");
        Assert.Contains(preview.Lines, line => line.Kind == DiffLineKind.Added && line.Text == "work");
        Assert.Equal(3, _dialogs.Shown.Count);
        Assert.Equal("newer\n", Read("a.txt"));
        Assert.True(_tab.DiscardCopies.HasCopies);
    }

    [Fact]
    public async Task Restore_WritesANewFileAndKeepsTheCopy()
    {
        await OpenAsync("newer");
        AnswerWith(DiscardCopyActionKind.Restore);

        await _main.DiscardCopies.OpenAsync(_tab);

        Assert.Equal("newer", Read("a.txt"));
        Assert.Equal("work", Read("a (restored).txt"));
        Assert.Equal("Restored the discard copy to 'a (restored).txt'.", _main.StatusMessage);
        Assert.True(_tab.DiscardCopies.HasCopies);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Delete_AsksFirst(bool confirm)
    {
        await OpenAsync("newer");
        AnswerWith(DiscardCopyActionKind.Delete);
        _dialogs.Answer(confirm);

        await _main.DiscardCopies.OpenAsync(_tab);

        Assert.True(Assert.IsType<ConfirmRequest>(_dialogs.Shown[1]).Dangerous);
        Assert.Equal(!confirm, _tab.DiscardCopies.HasCopies);
        Assert.Equal(!confirm, DiscardCopyOps.Read(Path.Combine(_repo.RepoPath, ".git")).Count == 1);
    }

    private void AnswerWith(DiscardCopyActionKind kind) =>
        _dialogs.Answer(new DiscardCopiesDialogResult(kind, _tab.DiscardCopies.Copies[0]));

    private string Read(string name) => File.ReadAllText(Path.Combine(_repo.RepoPath, name));

    // As after a crash: the copy of "work" is in the git folder, and nothing holds it.
    private async Task OpenAsync(string current)
    {
        _repo.WriteFile("a.txt", "work\n");
        _repo.Commit("First");
        _repo.WriteFile("a.txt", "work");
        using (WorktreeFileCopy.Create(Path.Combine(_repo.RepoPath, "a.txt"), Path.Combine(_repo.RepoPath, ".git"), "a.txt"))
        {
        }

        _repo.WriteFile("a.txt", current);
        var ui = new InlineUiDispatcher();
        _main = new MainWindowViewModel(
            new SettingsStore(Path.Combine(_folder, "settings.json")),
            fileLog: null,
            new FakeBin(),
            ui,
            _dialogs,
            cacheDirectory: Path.Combine(_folder, "cache"),
            toHexColor: ColorText.ToHex);
        _main.LoadPreferences();
        _tab = await TestTab.OpenAsync(_repo, ui);
        _main.Tabs.Add(_tab);
        _main.ActiveTab = _tab;
        _tab.SetRefreshMode(RefreshMode.Paused);
        await _tab.RefreshStatusAsync();
        var watch = Stopwatch.StartNew();
        while (!_tab.DiscardCopies.HasCopies)
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "The status read did not list the copy.");
            await Task.Delay(10);
        }
    }
}
