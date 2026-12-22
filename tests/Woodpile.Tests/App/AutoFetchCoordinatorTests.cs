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
