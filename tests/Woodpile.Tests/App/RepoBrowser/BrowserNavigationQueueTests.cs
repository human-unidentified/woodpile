using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class BrowserNavigationQueueTests
{
    [Fact]
    public async Task InitializationHeldOpen_OnlyTheLatestPendingRequestNavigates()
    {
        var initialization = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var navigated = new List<string>();
        var queue = new BrowserNavigationQueue(
            () => initialization.Task,
            (request, _) =>
            {
                navigated.Add(request.Path);
                return Task.FromResult(BrowserPathSelection.Exact);
            });
        queue.Start();

        var first = queue.Post(Request("first.txt"));
        var second = queue.Post(Request("second.txt"));
        var third = queue.Post(Request("third.txt"));

        Assert.Equal(BrowserPathSelection.Superseded, await first);
        Assert.Equal(BrowserPathSelection.Superseded, await second);
        initialization.SetResult();
        Assert.Equal(BrowserPathSelection.Exact, await third.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal(["third.txt"], navigated);
        queue.Close();
    }

    [Fact]
    public async Task PostingWhileNavigating_CancelsTheActiveRequestAndRunsTheLatest()
    {
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstToken = CancellationToken.None;
        var navigated = new List<string>();
        var queue = new BrowserNavigationQueue(
            () => Task.CompletedTask,
            async (request, token) =>
            {
                navigated.Add(request.Path);
                if (request.Path == "first.txt")
                {
                    firstToken = token;
                    firstStarted.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }

                return BrowserPathSelection.Exact;
            });
        queue.Start();

        var first = queue.Post(Request("first.txt"));
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var second = queue.Post(Request("second.txt"));

        Assert.Equal(BrowserPathSelection.Superseded, await first.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.True(firstToken.IsCancellationRequested);
        Assert.Equal(BrowserPathSelection.Exact, await second.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal(["first.txt", "second.txt"], navigated);
        queue.Close();
    }

    [Fact]
    public async Task CloseWhileInitializationIsHeld_StopsPendingNavigation()
    {
        var initialization = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var navigated = 0;
        var queue = new BrowserNavigationQueue(
            () => initialization.Task,
            (_, _) =>
            {
                navigated++;
                return Task.FromResult(BrowserPathSelection.Exact);
            });
        queue.Start();

        var pending = queue.Post(Request("first.txt"));
        queue.Close();
        initialization.SetResult();

        Assert.Equal(BrowserPathSelection.Superseded, await pending.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        await queue.Completion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(0, navigated);
        Assert.Equal(BrowserPathSelection.Superseded, await queue.Post(Request("second.txt")));
    }

    [Fact]
    public async Task PostAtPendingHandoff_CancelsTheOldRequestBeforeItNavigates()
    {
        var navigated = new List<string>();
        Task<BrowserPathSelection>? newer = null;
        var queue = new BrowserNavigationQueue(
            () => Task.CompletedTask,
            (request, _) =>
            {
                navigated.Add(request.Path);
                return Task.FromResult(BrowserPathSelection.Exact);
            });
        queue.AfterPendingTaken = () =>
        {
            queue.AfterPendingTaken = null;
            newer = queue.Post(Request("newer.txt"));
        };
        queue.Start();

        var older = await queue.Post(Request("older.txt")).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(BrowserPathSelection.Superseded, older);
        Assert.NotNull(newer);
        Assert.Equal(BrowserPathSelection.Exact, await newer.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal(["newer.txt"], navigated);
        queue.Close();
    }

    [Fact]
    public async Task CloseWhileRunnerIsExiting_DoesNotThrowFromAnotherThread()
    {
        for (var i = 0; i < 200; i++)
        {
            var queue = new BrowserNavigationQueue(
                () => Task.CompletedTask,
                (_, _) => Task.FromResult(BrowserPathSelection.Exact));
            queue.Start();
            var pending = queue.Post(Request("first.txt"));
            Assert.Equal(BrowserPathSelection.Exact, await pending.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

            var first = Task.Run(queue.Close, TestContext.Current.CancellationToken);
            var second = Task.Run(queue.Close, TestContext.Current.CancellationToken);
            await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(BrowserPathSelection.Superseded, await queue.Post(Request("second.txt")));
        }
    }

    private static BrowserNavigationRequest Request(string path) =>
        new(BrowserReference.Named("refs/heads/main"), path, TreeEntryKind.Blob, BrowserDetailMode.History, 1);
}
