namespace Woodpile.App.ViewModels;

public static class TimeLimitedCheck
{
    public static async Task<bool> RunAsync(
        Func<CancellationToken, Task> check,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            await check(timeoutSource.Token);
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return true;
        }
    }
}
