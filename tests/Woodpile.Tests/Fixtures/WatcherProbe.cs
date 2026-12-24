using System.Collections.Concurrent;
using System.Reflection;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;

namespace Woodpile.Tests.Fixtures;

// Counts the events of one watcher and records the git commands that it runs.
internal sealed class WatcherProbe : ICommandLog, IDisposable
{
    // Longer than the 300 ms debounce of the watchers.
    public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(600);

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    // A watcher reports a change when git does not answer within its limit. On a loaded machine the product
    // limit of 1 s is too short, and a test that expects no event then fails.
    private static readonly TimeSpan GitLimit = TimeSpan.FromSeconds(30);

    private readonly ConcurrentQueue<string> _commands = new();
    private readonly IDisposable _watcher;
    private readonly string _tree;
    private int _events;
    private int _errors;

    public WatcherProbe(TempRepo repo, string tree, bool worktreeWatcher)
    {
        _tree = tree;
        var runner = new GitRunner(repo.Runner.ExecutablePath, this);
        if (worktreeWatcher)
        {
            var watcher = new WorktreeWatcher(tree, runner, GitLimit);
            watcher.Activity += (_, _) => Interlocked.Increment(ref _events);
            _watcher = watcher;
        }
        else
        {
            var commonDir = Path.Combine(repo.RepoPath, ".git");
            var gitDir = tree == repo.RepoPath ? commonDir : Path.Combine(commonDir, "worktrees", Path.GetFileName(tree));
            var watcher = new RepoWatcher(tree, gitDir, commonDir, runner, GitLimit);
            watcher.Changed += (_, _) => Interlocked.Increment(ref _events);
            _watcher = watcher;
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

    public int Events => Volatile.Read(ref _events);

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
            await Task.Delay(20);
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
    public async Task LoseEventsAsync(Action change)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var isWorktree = _watcher is WorktreeWatcher;
        var type = _watcher.GetType();
        var files = (FileSystemWatcher)type.GetField(isWorktree ? "_watcher" : "_workingWatcher", flags)!.GetValue(_watcher)!;
        files.EnableRaisingEvents = false;
        change();
        await Task.Delay(Settle);
        files.EnableRaisingEvents = true;
        type.GetMethod(isWorktree ? "OnError" : "OnWatcherError", flags)!
            .Invoke(_watcher, [files, new ErrorEventArgs(new InternalBufferOverflowException())]);
    }

    public async Task AssertQuietAsync()
    {
        await Task.Delay(Settle);
        Assert.Equal(0, Volatile.Read(ref _events));
    }

    public async Task SettleAsync()
    {
        await Task.Delay(Settle);
        Interlocked.Exchange(ref _events, 0);
    }

    /// <summary>Makes one change, waits for its event and then for the watcher to become quiet.</summary>
    public async Task ChangeAndSettleAsync(Action change)
    {
        Interlocked.Exchange(ref _events, 0);
        change();
        var end = DateTime.UtcNow + Limit;
        while (Volatile.Read(ref _events) == 0)
        {
            Assert.True(DateTime.UtcNow < end, "The watcher did not raise an event.");
            await Task.Delay(20);
        }

        await SettleAsync();
    }

    // Repeats the change, so a slow machine or a late watcher does not fail the test.
    public async Task WaitForEventAsync(Action<int> change)
    {
        Interlocked.Exchange(ref _events, 0);
        var end = DateTime.UtcNow + Limit;
        for (var attempt = 0; Volatile.Read(ref _events) == 0; attempt++)
        {
            Assert.True(DateTime.UtcNow < end, "The watcher did not raise an event.");
            change(attempt);
            await Task.Delay(Settle);
        }
    }
}
