using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class TimeLimitedCheckTests
{
    [Fact]
    public async Task RunAsync_whenCheckIsSlow_reportsTimeout()
    {
        var timedOut = await TimeLimitedCheck.RunAsync(
            token => Task.Delay(TimeSpan.FromSeconds(30), token),
            TimeSpan.FromMilliseconds(20),
            CancellationToken.None);

        Assert.True(timedOut);
    }

    [Fact]
    public async Task RunAsync_whenCheckEndsBeforeTheTimer_doesNotReportTimeout()
    {
        var timedOut = await TimeLimitedCheck.RunAsync(
            _ => Task.CompletedTask,
            TimeSpan.FromMilliseconds(20),
            CancellationToken.None);
        await Task.Delay(100);

        Assert.False(timedOut);
    }

    [Fact]
    public async Task RunAsync_whenCallerCancels_throwsInsteadOfReportingTimeout()
    {
        using var cts = new CancellationTokenSource();
        var run = TimeLimitedCheck.RunAsync(
            token => Task.Delay(TimeSpan.FromSeconds(30), token),
            TimeSpan.FromSeconds(30),
            cts.Token);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }
}
