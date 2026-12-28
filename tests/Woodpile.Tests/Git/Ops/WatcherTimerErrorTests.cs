using Woodpile.Git.Ops;
using Woodpile.Platform.Logging;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

public sealed class WatcherTimerErrorTests : IDisposable
{
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);
    private readonly string _root = Directory.CreateTempSubdirectory("woodpile-watcher-error-").FullName;

    public void Dispose() => TestDirectory.Delete(_root);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThrowingSubscriber_IsCaughtAndLogged(bool worktreeWatcher)
    {
        var tree = Path.Combine(_root, $"repo-{worktreeWatcher}");
        Directory.CreateDirectory(tree);
        var log = new FileLog(Path.Combine(_root, $"logs-{worktreeWatcher}"));
        using var watcher = new Watcher(tree, worktreeWatcher, log);
        var error = new InvalidOperationException("Subscriber failed.");
        watcher.Subscribe(() => throw error, out var unsubscribeThrowing);
        var file = Path.Combine(tree, "file.txt");

        await WriteUntilAsync(file, () => ReadLog(log).Contains("Subscriber failed.", StringComparison.Ordinal));

        var text = ReadLog(log);
        Assert.Contains("| ERROR | app |", text);
        Assert.Contains("System.InvalidOperationException: Subscriber failed.", text);

        unsubscribeThrowing();
        var raised = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.Subscribe(() => raised.TrySetResult(true), out _);
        await WriteUntilAsync(file, () => raised.Task.IsCompleted);
        Assert.True(await raised.Task);
    }

    private static async Task WriteUntilAsync(string file, Func<bool> condition)
    {
        var end = DateTime.UtcNow + Limit;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < end, "The watcher did not finish the expected callback.");
            File.WriteAllText(file, Guid.NewGuid().ToString());
            var attemptEnd = DateTime.UtcNow + AttemptTimeout;
            while (!condition() && DateTime.UtcNow < attemptEnd)
            {
                await Task.Delay(25);
            }
        }
    }

    private static string ReadLog(FileLog log)
    {
        try
        {
            return File.Exists(log.CurrentLogPath) ? File.ReadAllText(log.CurrentLogPath) : string.Empty;
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    private sealed class Watcher : IDisposable
    {
        private readonly RepoWatcher? _repoWatcher;
        private readonly WorktreeWatcher? _worktreeWatcher;

        public Watcher(string watcherTree, bool worktreeWatcher, FileLog log)
        {
            if (worktreeWatcher)
            {
                _worktreeWatcher = new WorktreeWatcher(watcherTree, log: log);
            }
            else
            {
                _repoWatcher = new RepoWatcher(watcherTree, Path.Combine(watcherTree, ".git"), log: log);
            }
        }

        public void Subscribe(Action onEvent, out Action unsubscribe)
        {
            if (_worktreeWatcher is not null)
            {
                EventHandler handler = (_, _) => onEvent();
                _worktreeWatcher.Activity += handler;
                unsubscribe = () => _worktreeWatcher.Activity -= handler;
            }
            else
            {
                EventHandler<RepoChangeKind> handler = (_, _) => onEvent();
                _repoWatcher!.Changed += handler;
                unsubscribe = () => _repoWatcher.Changed -= handler;
            }
        }

        public void Dispose()
        {
            _repoWatcher?.Dispose();
            _worktreeWatcher?.Dispose();
        }
    }
}
