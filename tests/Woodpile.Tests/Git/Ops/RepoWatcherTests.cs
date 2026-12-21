using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RepoWatcherTests
{
    // Longer than the 300 ms debounce of RepoWatcher, so events from the setup are gone.
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(1);
    private const int MaxAttempts = 5;

    [Fact]
    public async Task WorkingTreeChange_RaisesDebouncedStatusEvent()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base");
        using var watcher = CreateWatcher(repo);

        var kind = await WaitForChangeAsync(
            watcher,
            kind => kind.HasFlag(RepoChangeKind.Status),
            attempt => repo.WriteFile("file.txt", $"change {attempt}"));

        Assert.True(kind.HasFlag(RepoChangeKind.Status));
    }

    [Fact]
    public async Task RefChange_IncludesRefsFlagInEvent()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base");
        using var watcher = CreateWatcher(repo);

        var kind = await WaitForChangeAsync(
            watcher,
            kind => kind.HasFlag(RepoChangeKind.Refs),
            attempt => repo.Run("branch", "--force", "topic"));

        Assert.True(kind.HasFlag(RepoChangeKind.Refs));
        Assert.True(kind.HasFlag(RepoChangeKind.Status));
    }

    [Fact]
    public async Task WorktreeMetadataChange_IncludesWorktreesFlag()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base");
        using var watcher = CreateWatcher(repo);

        var kind = await WaitForChangeAsync(
            watcher,
            kind => kind.HasFlag(RepoChangeKind.Worktrees),
            attempt => WriteGitFile(repo, Path.Combine("worktrees", "topic", "HEAD"), attempt));

        Assert.True(kind.HasFlag(RepoChangeKind.Worktrees));
        Assert.True(kind.HasFlag(RepoChangeKind.Status));
    }

    [Fact]
    public async Task GitmodulesChange_IncludesSubmodulesFlag()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base");
        using var watcher = CreateWatcher(repo);

        var kind = await WaitForChangeAsync(
            watcher,
            kind => kind.HasFlag(RepoChangeKind.Submodules),
            attempt => repo.WriteFile(".gitmodules", $"[submodule \"x{attempt}\"]\n"));

        Assert.True(kind.HasFlag(RepoChangeKind.Submodules));
        Assert.True(kind.HasFlag(RepoChangeKind.Status));
    }

    [Fact]
    public async Task SubmoduleHeadChange_IncludesSubmodulesFlag()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base");
        using var watcher = CreateWatcher(repo);

        // On Linux a watch for a new folder starts after the folder exists, so the first file can be missed.
        // WaitForChangeAsync writes the file again until the event arrives.
        var kind = await WaitForChangeAsync(
            watcher,
            kind => kind.HasFlag(RepoChangeKind.Submodules),
            attempt => WriteGitFile(repo, Path.Combine("modules", "libs", "child", "HEAD"), attempt));

        Assert.True(kind.HasFlag(RepoChangeKind.Submodules));
        Assert.True(kind.HasFlag(RepoChangeKind.Status));
    }

    [Fact]
    public async Task LockFileInWorkingTree_RaisesStatusEvent()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base");
        using var watcher = CreateWatcher(repo);

        var kind = await WaitForChangeAsync(
            watcher,
            kind => kind.HasFlag(RepoChangeKind.Status),
            attempt => repo.WriteFile("yarn.lock", $"lock {attempt}"));

        Assert.True(kind.HasFlag(RepoChangeKind.Status));
    }

    private static RepoWatcher CreateWatcher(TempRepo repo) =>
        new(repo.RepoPath, Path.Combine(repo.RepoPath, ".git"));

    private static void WriteGitFile(TempRepo repo, string relativePath, int attempt)
    {
        var path = Path.Combine(repo.RepoPath, ".git", relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"ref: refs/heads/topic{attempt}\n");
    }

    private static async Task<RepoChangeKind> WaitForChangeAsync(
        RepoWatcher watcher,
        Func<RepoChangeKind, bool> isExpected,
        Action<int> change)
    {
        await Task.Delay(SettleTime);
        var changed = new TaskCompletionSource<RepoChangeKind>(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.Changed += (_, kind) =>
        {
            if (isExpected(kind))
            {
                changed.TrySetResult(kind);
            }
        };

        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            change(attempt);
            if (await Task.WhenAny(changed.Task, Task.Delay(AttemptTimeout)) == changed.Task)
            {
                return await changed.Task;
            }
        }

        throw new TimeoutException("The watcher did not raise the expected event.");
    }
}
