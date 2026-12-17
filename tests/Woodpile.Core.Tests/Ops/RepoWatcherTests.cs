using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class RepoWatcherTests
{
    [Fact]
    public async Task WorkingTreeChange_RaisesDebouncedStatusEvent()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base");
        using var watcher = new RepoWatcher(repo.RepoPath, Path.Combine(repo.RepoPath, ".git"));
        var changed = new TaskCompletionSource<RepoChangeKind>(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.Changed += (_, kind) => changed.TrySetResult(kind);

        await Task.Delay(100);
        repo.WriteFile("file.txt", "two");

        var completed = await Task.WhenAny(changed.Task, Task.Delay(4000));
        Assert.Same(changed.Task, completed);
        Assert.True(changed.Task.IsCompletedSuccessfully);
    }
}
