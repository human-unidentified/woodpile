using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class ClosedTabQueueGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-closed-tab-").FullName;
    private readonly InlineUiDispatcher _ui = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private MainWindowViewModel _main = null!;
    private RepoTabViewModel _tab = null!;

    public ClosedTabQueueGitTests()
    {
        SharedStart.CopyTo(_repo, nameof(ClosedTabQueueGitTests), repo =>
        {
            repo.WriteFile("a.txt", "first");
            repo.Commit("Add a file");
        });
        _repo.WriteFile("a.txt", "changed");
    }

    public void Dispose()
    {
        _tab.Dispose();
        _repo.Dispose();
        TestDirectory.Delete(_folder);
    }

    [Fact]
    public Task StageThatWaitsInTheQueue_DoesNotRunAfterTheTabCloses() => UiThread.Run(async () =>
    {
        await OpenAsync();
        // The queue belongs to the repository, so a command of another worktree tab holds it too.
        var other = _tab.Session.RunMutatingAsync(_ => _gate.Task);
        var stage = _main.Operations.RunQuietAsync(_tab, "Stage all", token => _tab.StageAllAsync(cancellationToken: token));

        _main.CloseTab(_tab);
        _gate.SetResult();
        await Task.WhenAll(other, stage).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Empty(_repo.Run("diff", "--cached", "--name-only").StandardOutput);
        Assert.Empty(_dialogs.Shown);
        Assert.Equal(0, _main.Operations.QuietFailures);
        Assert.False(_tab.IsBusy);
    });

    [Fact]
    public Task CommandThatRuns_IsNotCancelledWhenTheTabCloses() => UiThread.Run(async () =>
    {
        await OpenAsync();
        var cancelled = true;
        var command = _main.Operations.RunQuietAsync(_tab, "Stage all", token => _tab.RunMutatingAsync(
            async queued =>
            {
                await _gate.Task;
                cancelled = queued.IsCancellationRequested;
                await _repo.Runner.RunAsync(_repo.RepoPath, ["add", "-A"], cancellationToken: queued);
            },
            token));

        _main.CloseTab(_tab);
        _gate.SetResult();
        await command.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.False(cancelled);
        Assert.Equal("a.txt", _repo.Run("diff", "--cached", "--name-only").StandardOutput.Trim());
    });

    private async Task OpenAsync()
    {
        _main = TestMainViewModel.Create(new SettingsStore(Path.Combine(_folder, "settings.json")), _ui, _dialogs);
        _tab = await TestTab.OpenAsync(_repo, _ui);
        _main.Tabs.Add(_tab);
    }
}
