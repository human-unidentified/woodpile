using Woodpile.Git.Ops;
using Woodpile.Platform.Logging;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

public sealed class WatcherTimerErrorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("woodpile-watcher-error-").FullName;

    public void Dispose() => TestDirectory.Delete(_root);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThrowingSubscriber_IsCaughtAndLogged(bool worktreeWatcher)
    {
        var tree = Path.Combine(_root, $"missing-{worktreeWatcher}");
        var log = new FileLog(Path.Combine(_root, $"logs-{worktreeWatcher}"));
        var time = new ManualTimeProvider();
        using var watcher = new Watcher(tree, worktreeWatcher, log, time);
        var error = new InvalidOperationException("Subscriber failed.");
        watcher.Subscribe(() => throw error, out var unsubscribeThrowing);

        watcher.Change();
        time.Advance(TimeSpan.FromMilliseconds(EventPause.Milliseconds));

        var text = ReadLog(log);
        Assert.Contains("| ERROR | app |", text);
        Assert.Contains("System.InvalidOperationException: Subscriber failed.", text);

        unsubscribeThrowing();
        var raised = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.Subscribe(() => raised.TrySetResult(true), out _);
        watcher.Change();
        time.Advance(TimeSpan.FromMilliseconds(EventPause.Milliseconds));
        Assert.True(raised.Task.IsCompletedSuccessfully);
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
        private readonly string _tree;

        public Watcher(string tree, bool worktreeWatcher, FileLog log, TimeProvider time)
        {
            _tree = tree;
            if (worktreeWatcher)
            {
                _worktreeWatcher = new WorktreeWatcher(tree, null, WorkingTreeChanges.DefaultCheckLimit, time, log);
            }
            else
            {
                _repoWatcher = new RepoWatcher(
                    tree,
                    Path.Combine(tree, ".git"),
                    null,
                    null,
                    WorkingTreeChanges.DefaultCheckLimit,
                    time,
                    log);
            }
        }

        public void Change()
        {
            var path = Path.Combine(_tree, "src", "a.txt");
            if (_worktreeWatcher is not null)
            {
                _worktreeWatcher.HandleChange(path, WatcherChangeTypes.Changed);
            }
            else
            {
                _repoWatcher?.HandleWorkingChange(path, WatcherChangeTypes.Changed);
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
