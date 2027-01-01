using System.Diagnostics;
using Woodpile.Git.Search;

namespace Woodpile.Tests.Git.Search;

public sealed class PathIndexBuildCoordinatorTests
{
    private static readonly string CommonDir = Path.Combine(Path.GetTempPath(), "woodpile-no-repo", ".git");
    private static readonly string CachePath = Path.Combine(Path.GetTempPath(), "woodpile-no-repo", "paths.bin");

    [Fact]
    public void Release_DropsTheIndex()
    {
        var coordinator = new PathIndexBuildCoordinator(priorityClass: ProcessPriorityClass.Normal);
        var index = coordinator.GetOrLoad(CommonDir, CachePath, TestContext.Current.CancellationToken);

        coordinator.Release(CommonDir + Path.DirectorySeparatorChar);

        Assert.NotSame(index, coordinator.GetOrLoad(CommonDir, CachePath, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Release_KeepsTheIndexOfAnotherRepository()
    {
        var coordinator = new PathIndexBuildCoordinator(priorityClass: ProcessPriorityClass.Normal);
        var other = Path.Combine(Path.GetTempPath(), "woodpile-other", ".git");
        var index = coordinator.GetOrLoad(other, CachePath, TestContext.Current.CancellationToken);

        coordinator.Release(CommonDir);

        Assert.Same(index, coordinator.GetOrLoad(other, CachePath, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Release_DoesNotWaitForALoad()
    {
        using var isLoading = new ManualResetEventSlim();
        using var canFinish = new ManualResetEventSlim();
        var coordinator = new PathIndexBuildCoordinator(_ =>
        {
            isLoading.Set();
            canFinish.Wait(TimeSpan.FromSeconds(30), cancellationToken: TestContext.Current.CancellationToken);
            return new PathIndex();
        }, ProcessPriorityClass.Normal);
        var load = Task.Run(() => coordinator.GetOrLoad(CommonDir, CachePath, cancellationToken: TestContext.Current.CancellationToken));
        Assert.True(isLoading.Wait(TimeSpan.FromSeconds(10), cancellationToken: TestContext.Current.CancellationToken));

        var release = Task.Run(() => coordinator.Release(CommonDir), TestContext.Current.CancellationToken);
        var isReleased = await Task.WhenAny(release, Task.Delay(TimeSpan.FromSeconds(5), cancellationToken: TestContext.Current.CancellationToken)) == release;
        canFinish.Set();
        var late = await load;

        Assert.True(isReleased);
        Assert.NotSame(late, coordinator.GetOrLoad(CommonDir, CachePath, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void GetOrLoad_TwoCallers_LoadOnce()
    {
        var loads = 0;
        using var canFinish = new ManualResetEventSlim();
        var coordinator = new PathIndexBuildCoordinator(_ =>
        {
            Interlocked.Increment(ref loads);
            canFinish.Wait(TimeSpan.FromSeconds(30), cancellationToken: TestContext.Current.CancellationToken);
            return new PathIndex();
        }, ProcessPriorityClass.Normal);
        var indexes = new PathIndex[2];
        var callers = Enumerable.Range(0, indexes.Length)
            .Select(caller => new Thread(() => indexes[caller] = coordinator.GetOrLoad(CommonDir, CachePath, cancellationToken: TestContext.Current.CancellationToken)))
            .ToArray();
        foreach (var caller in callers)
        {
            caller.Start();
        }

        // One caller waits in the load, and the other one waits for it.
        Assert.True(SpinWait.SpinUntil(
            () => Volatile.Read(ref loads) > 0
                && callers.All(caller => caller.ThreadState.HasFlag(System.Threading.ThreadState.WaitSleepJoin)),
            TimeSpan.FromSeconds(30)));
        canFinish.Set();
        foreach (var caller in callers)
        {
            caller.Join();
        }

        Assert.Same(indexes[0], indexes[1]);
        Assert.Equal(1, loads);
    }

    [Fact]
    public void GetOrLoad_AfterAFailedLoad_LoadsAgain()
    {
        var index = new PathIndex();
        var loads = 0;
        var coordinator = new PathIndexBuildCoordinator(_ => ++loads == 1 ? throw new InvalidOperationException() : index, ProcessPriorityClass.Normal);

        Assert.Throws<InvalidOperationException>(() => coordinator.GetOrLoad(CommonDir, CachePath, TestContext.Current.CancellationToken));

        Assert.Same(index, coordinator.GetOrLoad(CommonDir, CachePath, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void GetOrLoad_OfAClosedTab_DoesNotBringTheIndexBack()
    {
        var coordinator = new PathIndexBuildCoordinator(priorityClass: ProcessPriorityClass.Normal);
        using var closed = new CancellationTokenSource();
        closed.Cancel();

        Assert.Throws<OperationCanceledException>(() => coordinator.GetOrLoad(CommonDir, CachePath, closed.Token));
    }
}
