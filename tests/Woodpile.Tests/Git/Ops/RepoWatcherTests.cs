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
    private const int OpenCount = 1000;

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpenWhileFilesChange_DoesNotThrow(bool worktreeWatcher)
    {
        // An exception in a watcher event handler ends the whole process, so a failure here stops the test run.
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base");
        using var stop = new CancellationTokenSource();
        var writers = Enumerable.Range(0, 4)
            .Select(writer => Task.Factory.StartNew(
                () =>
                {
                    // Own threads, so the thread pool stays free for the watcher events.
                    var path = Path.Combine(repo.RepoPath, $"busy{writer}.txt");
                    while (!stop.IsCancellationRequested)
                    {
                        File.WriteAllText(path, "x");
                    }
                },
                TaskCreationOptions.LongRunning))
            .ToArray();

        for (var i = 0; i < OpenCount; i++)
        {
            using IDisposable watcher = worktreeWatcher ? new WorktreeWatcher(repo.RepoPath) : CreateWatcher(repo);
        }

        await stop.CancelAsync();
        await Task.WhenAll(writers);
    }

    [Fact]
    public async Task FsmonitorCookie_RaisesNoEvent()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base");
        var cookies = Path.Combine(repo.RepoPath, ".git", "fsmonitor--daemon", "cookies");
        Directory.CreateDirectory(cookies);
        await Task.Delay(SettleTime);
        using var watcher = CreateWatcher(repo);
        var events = 0;
        watcher.Changed += (_, _) => Interlocked.Increment(ref events);

        var cookie = Path.Combine(cookies, "1234-0");
        File.WriteAllText(cookie, string.Empty);
        File.Delete(cookie);
        await Task.Delay(AttemptTimeout);

        Assert.Equal(0, events);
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
