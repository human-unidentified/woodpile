using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

public sealed class WatcherDelayTests
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(EventPause.Milliseconds);

    [Fact]
    public void WorkingTreeChange_WaitsForQuietPause()
    {
        var tree = MissingTree();
        var time = new ManualTimeProvider();
        using var watcher = CreateRepoWatcher(tree, time);
        var events = RecordRepoEvents(watcher);

        watcher.HandleWorkingChange(Path.Combine(tree, "src", "a.txt"), WatcherChangeTypes.Changed);
        time.Advance(Debounce - TimeSpan.FromMilliseconds(1));
        Assert.Empty(events);

        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal([RepoChangeKind.Status], events);
    }

    [Fact]
    public void RepeatedWorkingTreeChanges_CoalesceIntoOneEvent()
    {
        var tree = MissingTree();
        var time = new ManualTimeProvider();
        using var watcher = CreateRepoWatcher(tree, time);
        var events = RecordRepoEvents(watcher);

        watcher.HandleWorkingChange(Path.Combine(tree, "src", "a.txt"), WatcherChangeTypes.Changed);
        time.Advance(TimeSpan.FromMilliseconds(200));
        watcher.HandleWorkingChange(Path.Combine(tree, "src", "b.txt"), WatcherChangeTypes.Created);
        time.Advance(Debounce - TimeSpan.FromMilliseconds(1));
        Assert.Empty(events);

        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal([RepoChangeKind.Status], events);

        time.Advance(TimeSpan.FromSeconds(10));
        watcher.HandleWorkingChange(Path.Combine(tree, "src", "a.txt"), WatcherChangeTypes.Changed);
        time.Advance(Debounce - TimeSpan.FromMilliseconds(1));
        Assert.Single(events);

        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, events.Count);
    }

    [Fact]
    public void ContinuousWorkingTreeChanges_RaiseWithinTwoSeconds()
    {
        var tree = MissingTree();
        var time = new ManualTimeProvider();
        using var watcher = CreateRepoWatcher(tree, time);
        var events = RecordRepoEvents(watcher);

        for (var index = 0; index < 19; index++)
        {
            watcher.HandleWorkingChange(Path.Combine(tree, "src", $"file{index}.txt"), WatcherChangeTypes.Changed);
            time.Advance(TimeSpan.FromMilliseconds(100));
        }

        Assert.Empty(events);

        watcher.HandleWorkingChange(Path.Combine(tree, "src", "last.txt"), WatcherChangeTypes.Changed);
        time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Single(events);
    }

    [Fact]
    public void ContinuousWorktreeChanges_RaiseWithinTwoSeconds()
    {
        var tree = MissingTree();
        var time = new ManualTimeProvider();
        using var watcher = new WorktreeWatcher(tree, null, WorkingTreeChanges.DefaultCheckLimit, time);
        var events = RecordWorktreeEvents(watcher);

        for (var index = 0; index < 19; index++)
        {
            watcher.HandleChange(Path.Combine(tree, "src", $"file{index}.txt"), WatcherChangeTypes.Changed);
            time.Advance(TimeSpan.FromMilliseconds(100));
        }

        Assert.Empty(events);

        watcher.HandleChange(Path.Combine(tree, "src", "last.txt"), WatcherChangeTypes.Changed);
        time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Single(events);
    }

    [Fact]
    public void GitChanges_CoalesceKindsAndWaitForPause()
    {
        var tree = MissingTree();
        var time = new ManualTimeProvider();
        using var watcher = CreateRepoWatcher(tree, time);
        var events = RecordRepoEvents(watcher);

        watcher.HandleGitChange(Path.Combine(tree, ".git", "refs", "heads", "main"), WatcherChangeTypes.Changed);
        time.Advance(TimeSpan.FromMilliseconds(200));
        watcher.HandleGitChange(Path.Combine(tree, ".git", "worktrees", "topic", "HEAD"), WatcherChangeTypes.Created);
        time.Advance(Debounce - TimeSpan.FromMilliseconds(1));
        Assert.Empty(events);

        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(
            [RepoChangeKind.Status | RepoChangeKind.Refs | RepoChangeKind.Worktrees],
            events);
    }

    [Fact]
    public void IgnoredPaths_RaiseNoEvent()
    {
        var tree = MissingTree();
        var time = new ManualTimeProvider();
        using var watcher = CreateRepoWatcher(tree, time);
        var events = RecordRepoEvents(watcher);

        watcher.HandleWorkingChange(Path.Combine(tree, ".git", "index"), WatcherChangeTypes.Changed);
        watcher.HandleGitChange(Path.Combine(tree, ".git", "index.lock"), WatcherChangeTypes.Created);
        watcher.HandleGitChange(Path.Combine(tree, ".git", "objects", "ab", "cd"), WatcherChangeTypes.Created);
        time.Advance(TimeSpan.FromSeconds(5));

        Assert.Empty(events);
    }

    [Fact]
    public void DisposedWatcher_DoesNotRaiseScheduledEvent()
    {
        var tree = MissingTree();
        var time = new ManualTimeProvider();
        var watcher = CreateRepoWatcher(tree, time);
        var events = RecordRepoEvents(watcher);

        watcher.HandleWorkingChange(Path.Combine(tree, "src", "a.txt"), WatcherChangeTypes.Changed);
        watcher.Dispose();
        time.Advance(TimeSpan.FromSeconds(5));

        Assert.Empty(events);
    }

    [Fact]
    public void WorktreeChange_WaitsForQuietPause()
    {
        var tree = MissingTree();
        var time = new ManualTimeProvider();
        using var watcher = new WorktreeWatcher(tree, null, WorkingTreeChanges.DefaultCheckLimit, time);
        var events = RecordWorktreeEvents(watcher);

        watcher.HandleChange(Path.Combine(tree, "src", "a.txt"), WatcherChangeTypes.Changed);
        time.Advance(Debounce - TimeSpan.FromMilliseconds(1));
        Assert.Empty(events);

        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Single(events);
    }

    [Fact]
    public void RepeatedWorktreeChanges_CoalesceIntoOneEvent()
    {
        var tree = MissingTree();
        var time = new ManualTimeProvider();
        using var watcher = new WorktreeWatcher(tree, null, WorkingTreeChanges.DefaultCheckLimit, time);
        var events = RecordWorktreeEvents(watcher);

        watcher.HandleChange(Path.Combine(tree, "src", "a.txt"), WatcherChangeTypes.Changed);
        time.Advance(TimeSpan.FromMilliseconds(200));
        watcher.HandleChange(Path.Combine(tree, "src", "b.txt"), WatcherChangeTypes.Created);
        time.Advance(Debounce - TimeSpan.FromMilliseconds(1));
        Assert.Empty(events);

        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Single(events);
    }

    [Fact]
    public void WorktreeIgnoredPath_RaisesNoEvent()
    {
        var tree = MissingTree();
        var time = new ManualTimeProvider();
        using var watcher = new WorktreeWatcher(tree, null, WorkingTreeChanges.DefaultCheckLimit, time);
        var events = RecordWorktreeEvents(watcher);

        watcher.HandleChange(Path.Combine(tree, ".git", "index"), WatcherChangeTypes.Changed);
        time.Advance(TimeSpan.FromSeconds(5));

        Assert.Empty(events);
    }

    private static string MissingTree() =>
        Path.Combine(Path.GetTempPath(), "woodpile-watcher-test-" + Guid.NewGuid().ToString("N"));

    private static RepoWatcher CreateRepoWatcher(string tree, ManualTimeProvider time) =>
        new(tree, Path.Combine(tree, ".git"), null, null, WorkingTreeChanges.DefaultCheckLimit, time);

    private static List<RepoChangeKind> RecordRepoEvents(RepoWatcher watcher)
    {
        var events = new List<RepoChangeKind>();
        watcher.Changed += (_, kind) => events.Add(kind);
        return events;
    }

    private static List<bool> RecordWorktreeEvents(WorktreeWatcher watcher)
    {
        var events = new List<bool>();
        watcher.Activity += (_, _) => events.Add(true);
        return events;
    }
}
