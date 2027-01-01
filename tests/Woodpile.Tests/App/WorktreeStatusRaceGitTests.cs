using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class WorktreeStatusRaceGitTests : IDisposable
{
    private readonly TempRepo _repo = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task SlowStatusOfARemovedWorktree_DoesNotChangeTheNewRowAtTheSamePath()
    {
        _repo.WriteFile("a.txt", "one\n");
        _repo.Commit("First");
        _repo.Run("worktree", "add", "--quiet", ".worktrees/w", "-b", "w");
        var path = Path.Combine(_repo.RepoPath, ".worktrees", "w");
        var runner = new GitRunner(_repo.Runner.ExecutablePath);
        var session = await RepoSession.OpenAsync(runner, _repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var ui = new InlineUiDispatcher { HoldPosts = true };
        var mode = RefreshMode.Paused;
        using var slots = new SemaphoreSlim(1, 1);
        using var list = new WorktreeListViewModel(
            session, ui, fileLog: null, slots, () => null, () => false, () => mode, () => false,
            () => Task.CompletedTask, (_, _) => Task.FromResult<string?>(null));
        await list.RefreshWorktreesAsync(TestContext.Current.CancellationToken);

        // The watcher tells the list that the worktree needs a status. It does not run while the mode is Paused.
        File.WriteAllText(Path.Combine(path, "first.txt"), "new");
        for (var attempt = 0; ui.PostedCount == 0; attempt++)
        {
            Assert.True(attempt < 600, "The watcher raised no event.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        ui.RunPosted();
        var oldRead = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.AsyncInvoked = task => oldRead.TrySetResult(task);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.StartGate = gate.Task;
        mode = RefreshMode.AtOnce;
        list.ResumeWorktreeStatus();
        var read = await oldRead.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        runner.StartGate = Task.CompletedTask;
        mode = RefreshMode.Paused;

        list.StopWorktreeMonitor(path);
        File.Delete(Path.Combine(path, "first.txt"));
        await list.RefreshWorktreesAsync(TestContext.Current.CancellationToken);
        var row = Assert.Single(list.Worktrees);
        Assert.Equal(0, row.ChangesCount);

        // The held read now sees other files than the new row.
        File.WriteAllText(Path.Combine(path, "second.txt"), "new");
        gate.SetResult();
        await read.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(0, row.ChangesCount);
    }
}
