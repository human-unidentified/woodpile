using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class AutoFetchCoordinatorTests
{
    [Fact]
    public void CancelRunning_CancelsOnlyMatchingCommonDir()
    {
        var coordinator = new AutoFetchCoordinator();
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        coordinator.TryBegin(@"C:\a\.git", first);
        coordinator.TryBegin(@"C:\b\.git", second);

        coordinator.CancelRunning(@"C:\a\.git");

        Assert.True(first.IsCancellationRequested);
        Assert.False(second.IsCancellationRequested);
    }

    [Fact]
    public void TryBegin_SameCommonDirTwice_ReturnsFalse()
    {
        var coordinator = new AutoFetchCoordinator();
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();

        Assert.True(coordinator.TryBegin(@"C:\a\.git", first));
        Assert.False(coordinator.TryBegin(@"C:\a\.git", second));

        coordinator.End(@"C:\a\.git");
        Assert.True(coordinator.TryBegin(@"C:\a\.git", second));
    }

    [Fact]
    public async Task StopAllAsync_WaitsUntilEveryFetchEnds()
    {
        var coordinator = new AutoFetchCoordinator();
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        coordinator.TryBegin(@"C:\a\.git", first);
        coordinator.TryBegin(@"C:\b\.git", second);

        var stop = coordinator.StopAllAsync();

        Assert.True(first.IsCancellationRequested);
        Assert.True(second.IsCancellationRequested);
        coordinator.End(@"C:\a\.git");
        Assert.False(stop.IsCompleted);
        Assert.True(coordinator.IsAnyRunning);
        coordinator.End(@"C:\b\.git");
        await stop.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(coordinator.IsAnyRunning);
    }

    [Fact]
    public void StopAllAsync_NothingRuns_IsComplete() =>
        Assert.True(new AutoFetchCoordinator().StopAllAsync().IsCompleted);

    [Fact]
    public void CancelRunning_AfterEnd_DoesNothing()
    {
        var coordinator = new AutoFetchCoordinator();
        var cancellation = new CancellationTokenSource();
        coordinator.TryBegin(@"C:\a\.git", cancellation);
        coordinator.End(@"C:\a\.git");
        cancellation.Dispose();

        coordinator.CancelRunning(@"C:\a\.git");
    }
}
