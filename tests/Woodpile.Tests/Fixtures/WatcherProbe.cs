using System.Collections.Concurrent;
using System.Reflection;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;

namespace Woodpile.Tests.Fixtures;

// Counts the events of one watcher and records the git commands that it runs.
internal sealed class WatcherProbe : ICommandLog, IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(10);

    // A watcher reports a change when git does not answer within its limit. On a loaded machine the product
    // limit of 1 s is too short, and a test that expects no event then fails.
    private static readonly TimeSpan GitLimit = TimeSpan.FromSeconds(30);

    private const string BarrierPrefix = "woodpile-barrier-";

    private readonly ConcurrentQueue<string> _commands = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _barriers = new();
    private readonly List<string> _barrierFolders = [];
    private readonly WatcherClock _clock = new();
    private readonly IDisposable _watcher;
    private readonly string _tree;
    private int _events;
    private int _errors;

    public WatcherProbe(TempRepo repo, string tree, bool worktreeWatcher)
    {
        _tree = tree;
        var runner = new GitRunner(repo.Runner.ExecutablePath, this);
        // Both watchers ignore this folder. It exists first, so only the barrier files raise events in it.
        var workingBarriers = Directory.CreateDirectory(Path.Combine(tree, ".worktrees")).FullName;
        if (worktreeWatcher)
        {
            var watcher = new WorktreeWatcher(tree, runner, GitLimit, _clock);
            watcher.Activity += (_, _) => Interlocked.Increment(ref _events);
            _watcher = watcher;
        }
        else
        {
            var commonDir = Path.Combine(repo.RepoPath, ".git");
            var gitDir = tree == repo.RepoPath ? commonDir : Path.Combine(commonDir, "worktrees", Path.GetFileName(tree));
            var watcher = new RepoWatcher(tree, gitDir, commonDir, runner, GitLimit, _clock);
            watcher.Changed += (_, _) => Interlocked.Increment(ref _events);
            _watcher = watcher;
        }

        foreach (var field in _watcher.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
        {
            // The index watcher sees only the index, so it cannot get a barrier file.
            if (field.GetValue(_watcher) is not FileSystemWatcher { Filter: not "index" } files)
            {
                continue;
            }

            // Added after the handlers of the watcher, so it runs after them.
            files.Created += OnBarrier;
            var isWorking = string.Equals(files.Path, Path.GetFullPath(tree), StringComparison.OrdinalIgnoreCase);
            _barrierFolders.Add(isWorking ? workingBarriers : files.Path);
        }
    }

    /// <summary>A repository with one commit. With rules, a second commit adds them as ".gitignore".</summary>
    public static TempRepo CreateRepo(string? ignoreRules = null) =>
        SharedStart.Create($"{nameof(WatcherProbe)} {ignoreRules}", repo =>
        {
            // The user's global config can turn on the monitor, which outlives a temp repository.
            repo.Run("config", "core.fsmonitor", "false");
            repo.WriteFile("src/a.txt", "one");
            repo.Commit("Base");
            if (ignoreRules is not null)
            {
                repo.WriteFile(".gitignore", ignoreRules);
                repo.Commit("Add the ignore rules");
            }
        });

    public static void Write(string tree, string relativePath, string content)
    {
        var path = Path.Combine(tree, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    /// <summary>The commands that the command log shows as errors.</summary>
    public int Errors => Volatile.Read(ref _errors);

    private int Events => Volatile.Read(ref _events);

    public void Log(CommandLogEntry entry)
    {
        if (entry.ExitCode != 0 && !entry.IsNormalExit)
        {
            Interlocked.Increment(ref _errors);
        }

        _commands.Enqueue(string.Join(' ', entry.Arguments));
    }

    public void Dispose() => _watcher.Dispose();

    public async Task WaitForCommandAsync(string text)
    {
        var end = DateTime.UtcNow + Limit;
        while (!_commands.Any(command => command.Contains(text, StringComparison.Ordinal)))
        {
            Assert.True(DateTime.UtcNow < end, $"No \"git {text}\" command ran.");
            await Task.Delay(PollInterval);
        }
    }

    /// <summary>Changes an ignored path until git answered for it, so the watcher knows the path.</summary>
    public async Task WriteIgnoredAsync(string relativePath)
    {
        Write(_tree, relativePath, "one");
        await WaitForCommandAsync("check-ignore");
        await SettleAsync();
    }

    // A real buffer overflow is not repeatable, so this stops the events and reports the error of an overflow.
    public void LoseEvents(Action change)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var isWorktree = _watcher is WorktreeWatcher;
        var type = _watcher.GetType();
        var files = (FileSystemWatcher)type.GetField(isWorktree ? "_watcher" : "_workingWatcher", flags)!.GetValue(_watcher)!;
        files.EnableRaisingEvents = false;
        change();
        files.EnableRaisingEvents = true;
        type.GetMethod(isWorktree ? "OnError" : "OnWatcherError", flags)!
            .Invoke(_watcher, [files, new ErrorEventArgs(new InternalBufferOverflowException())]);
    }

    /// <summary>Drops the answers of git, as their reuse time does.</summary>
    public void ExpireAnswers() => _clock.ExpireLongTimers();

    public async Task AssertQuietAsync()
    {
        await FlushAsync();
        Assert.Equal(0, Events);
    }

    public async Task SettleAsync()
    {
        await FlushAsync();
        Interlocked.Exchange(ref _events, 0);
    }

    /// <summary>Makes one change, waits for its event and then for the watcher to become quiet.</summary>
    public async Task ChangeAndSettleAsync(Action change)
    {
        Interlocked.Exchange(ref _events, 0);
        change();
        var end = DateTime.UtcNow + Limit;
        while (Events == 0)
        {
            Assert.True(DateTime.UtcNow < end, "The watcher did not raise an event.");
            await Task.Delay(PollInterval);
        }

        await SettleAsync();
    }

    // Repeats the change, because on Linux the watch for a new folder can miss its first file.
    public async Task WaitForEventAsync(Action<int> change)
    {
        Interlocked.Exchange(ref _events, 0);
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        for (var attempt = 0; Events == 0; attempt++)
        {
            Assert.True(DateTime.UtcNow < end, "The watcher did not raise an event.");
            change(attempt);
            await FlushAsync();
            if (Events == 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100));
            }
        }
    }

    // Waits until the watcher handled all earlier file events and finished its checks. The events of one
    // FileSystemWatcher arrive in order, so they all came before the event of the barrier file.
    private async Task FlushAsync()
    {
        foreach (var folder in _barrierFolders)
        {
            // Git and the watcher of the git folder ignore "*.lock".
            var name = $"{BarrierPrefix}{Guid.NewGuid():N}.lock";
            var seen = _barriers[name] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            File.WriteAllText(Path.Combine(folder, name), string.Empty);
            await seen.Task.WaitAsync(Limit);
        }

        var end = DateTime.UtcNow + Limit;
        while (!_clock.IsIdle)
        {
            Assert.True(DateTime.UtcNow < end, "The watcher did not finish its work.");
            await Task.Delay(PollInterval);
        }
    }

    private void OnBarrier(object sender, FileSystemEventArgs e)
    {
        if (_barriers.TryGetValue(Path.GetFileName(e.FullPath), out var seen))
        {
            seen.TrySetResult();
        }
    }
}
