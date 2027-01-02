using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

// What the user reads after a discard. No test here moves a new file: the tab has the real shell.
[Trait("Category", "Integration")]
public sealed class DiscardRunnerGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-discard-runner-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private RepoTabViewModel _tab = null!;
    private OperationRunner _runner = null!;

    public DiscardRunnerGitTests()
    {
        SharedStart.CopyTo(_repo, nameof(DiscardRunnerGitTests), repo =>
        {
            repo.WriteFile("a.txt", "original");
            repo.WriteFile("b.txt", "original");
            repo.Commit("Add files");
        });
        _repo.WriteFile("a.txt", "edited");
        _repo.WriteFile("b.txt", "edited");
    }

    public void Dispose()
    {
        _tab.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
    }

    private async Task OpenAsync()
    {
        var main = TestMainViewModel.Create(new SettingsStore(Path.Combine(_folder, "settings.json")), _ui, _dialogs);
        _runner = new OperationRunner(main, _dialogs, (_, _) => { });
        _tab = await TestTab.OpenAsync(_repo, _ui);
        main.Tabs.Add(_tab);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DiscardAll_StoppedBeforeTheFirstChange_SaysThatNothingWasDiscarded(bool inTheQueue) => UiThread.Run(async () =>
    {
        await OpenAsync();

        var gate = new TaskCompletionSource();
        var other = inTheQueue ? _tab.Session.RunMutatingAsync(_ => gate.Task) : Task.CompletedTask;

        var error = await _runner.RunAsync(_tab, ProgressTitle.For("Discard all"), (output, token) =>
        {
            var discard = inTheQueue ? DiscardAllAsync(output, token) : null;
            _tab.Progress.RequestStop();
            return discard ?? DiscardAllAsync(output, token);
        });
        gate.SetResult();
        await other;

        Assert.Equal("Stopped. Nothing was discarded.", error);
        Assert.Equal("Discard all cancelled", _tab.Progress.Title);
        Assert.Equal("edited", Read("a.txt"));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Discard_ThatOnlySkippedAFile_DoesNotCallItAFailure(bool all) => UiThread.Run(async () =>
    {
        await OpenAsync();

        _repo.WriteFile("ghost.txt", "new");
        _repo.Run("add", "-N", "ghost.txt");
        TestFileSystem.DeleteFile(Path.Combine(_repo.RepoPath, "ghost.txt"));
        var written = File.GetLastWriteTimeUtc(Path.Combine(_repo.RepoPath, "a.txt"));
        var shown = new Dictionary<string, FileStamp?> { ["a.txt"] = new FileStamp("edited".Length, written) };
        void SaveDuringTheDiscard(string output)
        {
            if (output.StartsWith('$') && output.Contains(" update-index ", StringComparison.Ordinal))
            {
                _repo.WriteFile("a.txt", "saved during the discard");
            }
        }

        string title;
        string? message;
        if (all)
        {
            message = await _runner.RunAsync(_tab, ProgressTitle.For("Discard all"), (_, token) =>
                _tab.DiscardAllChangesAsync(["a.txt", "b.txt", "ghost.txt"], [], shown, SaveDuringTheDiscard, token));
            title = _tab.Progress.Title;
        }
        else
        {
            _dialogs.Answer(FakeDialogs.Close);
            await _runner.RunQuietAsync(_tab, "Discard", token => _tab.DiscardChangesAsync(
                new DiscardSelection(["a.txt", "b.txt"], [], [], ["ghost.txt"], [], false), shown, SaveDuringTheDiscard, token));
            (title, message) = Assert.IsType<ShownError>(Assert.Single(_dialogs.Shown));
        }

        Assert.Equal("Some files were not discarded", title);
        Assert.Equal("'a.txt' changed on disk during the discard, so it was not discarded. Everything else was discarded.", message);
        Assert.Equal("saved during the discard", Read("a.txt"));
        Assert.Equal("original", Read("b.txt"));
    });

    private Task<string?> DiscardAllAsync(Action<string> output, CancellationToken token) =>
        _tab.DiscardAllChangesAsync(["a.txt", "b.txt"], [], new Dictionary<string, FileStamp?>(), output, token);

    private string Read(string path) => File.ReadAllText(Path.Combine(_repo.RepoPath, path));
}
