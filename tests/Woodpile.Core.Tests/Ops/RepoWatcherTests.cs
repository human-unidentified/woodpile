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
        var kind = await changed.Task;
        Assert.Equal(RepoChangeKind.Status, kind);
    }

    [Fact]
    public async Task RefChange_IncludesRefsFlagInEvent()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base");
        using var watcher = new RepoWatcher(repo.RepoPath, Path.Combine(repo.RepoPath, ".git"));
        var changed = new TaskCompletionSource<RepoChangeKind>(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.Changed += (_, kind) =>
        {
            if (kind.HasFlag(RepoChangeKind.Refs))
            {
                changed.TrySetResult(kind);
            }
        };

        await Task.Delay(100);
        repo.Run("branch", "topic");

        var completed = await Task.WhenAny(changed.Task, Task.Delay(4000));
        Assert.Same(changed.Task, completed);
        Assert.True(changed.Task.IsCompletedSuccessfully);
        var kind = await changed.Task;
        Assert.True(kind.HasFlag(RepoChangeKind.Refs));
        Assert.True(kind.HasFlag(RepoChangeKind.Status));
    }

    [Fact]
    public async Task WorktreeMetadataChange_IncludesWorktreesFlag()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base");
        using var watcher = new RepoWatcher(repo.RepoPath, Path.Combine(repo.RepoPath, ".git"));
        var changed = new TaskCompletionSource<RepoChangeKind>(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.Changed += (_, kind) =>
        {
            if (kind.HasFlag(RepoChangeKind.Worktrees))
            {
                changed.TrySetResult(kind);
            }
        };

        await Task.Delay(100);
        var worktreeDir = Path.Combine(repo.RepoPath, ".git", "worktrees", "topic");
        Directory.CreateDirectory(worktreeDir);
        File.WriteAllText(Path.Combine(worktreeDir, "HEAD"), "ref: refs/heads/topic\n");

        var completed = await Task.WhenAny(changed.Task, Task.Delay(4000));
        Assert.Same(changed.Task, completed);
        Assert.True(changed.Task.IsCompletedSuccessfully);
        var kind = await changed.Task;
        Assert.True(kind.HasFlag(RepoChangeKind.Worktrees));
        Assert.True(kind.HasFlag(RepoChangeKind.Status));
    }

    [Fact]
    public async Task GitmodulesChange_IncludesSubmodulesFlag()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base");
        using var watcher = new RepoWatcher(repo.RepoPath, Path.Combine(repo.RepoPath, ".git"));
        var changed = new TaskCompletionSource<RepoChangeKind>(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.Changed += (_, kind) =>
        {
            if (kind.HasFlag(RepoChangeKind.Submodules))
            {
                changed.TrySetResult(kind);
            }
        };

        await Task.Delay(100);
        repo.WriteFile(".gitmodules", "[submodule \"x\"]\n");

        var completed = await Task.WhenAny(changed.Task, Task.Delay(4000));
        Assert.Same(changed.Task, completed);
        Assert.True(changed.Task.IsCompletedSuccessfully);
        var kind = await changed.Task;
        Assert.True(kind.HasFlag(RepoChangeKind.Submodules));
        Assert.True(kind.HasFlag(RepoChangeKind.Status));
    }

    [Fact]
    public async Task SubmoduleHeadChange_IncludesSubmodulesFlag()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base");
        using var watcher = new RepoWatcher(repo.RepoPath, Path.Combine(repo.RepoPath, ".git"));
        var changed = new TaskCompletionSource<RepoChangeKind>(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.Changed += (_, kind) =>
        {
            if (kind.HasFlag(RepoChangeKind.Submodules))
            {
                changed.TrySetResult(kind);
            }
        };

        await Task.Delay(100);
        var moduleDir = Path.Combine(repo.RepoPath, ".git", "modules", "libs", "child");
        Directory.CreateDirectory(moduleDir);
        File.WriteAllText(Path.Combine(moduleDir, "HEAD"), "ref: refs/heads/main\n");

        var completed = await Task.WhenAny(changed.Task, Task.Delay(4000));
        Assert.Same(changed.Task, completed);
        Assert.True(changed.Task.IsCompletedSuccessfully);
        var kind = await changed.Task;
        Assert.True(kind.HasFlag(RepoChangeKind.Submodules));
        Assert.True(kind.HasFlag(RepoChangeKind.Status));
    }

    [Fact]
    public async Task LockFileInWorkingTree_RaisesStatusEvent()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base");
        using var watcher = new RepoWatcher(repo.RepoPath, Path.Combine(repo.RepoPath, ".git"));
        var changed = new TaskCompletionSource<RepoChangeKind>(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.Changed += (_, kind) => changed.TrySetResult(kind);

        await Task.Delay(100);
        repo.WriteFile("yarn.lock", "lock");

        var completed = await Task.WhenAny(changed.Task, Task.Delay(4000));
        Assert.Same(changed.Task, completed);
        Assert.True(changed.Task.IsCompletedSuccessfully);
        Assert.Equal(RepoChangeKind.Status, await changed.Task);
    }
}
