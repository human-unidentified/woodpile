using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class PendingCommandsGitTests
{
    [Fact]
    public async Task CommandThatWaitsInTheQueue_IsBusyUntilItWrote()
    {
        using var repo = new TempRepo();
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var release = new TaskCompletionSource();
        var holder = session.RunMutatingAsync(_ => release.Task, TestContext.Current.CancellationToken);
        var commands = new PendingCommands();
        var written = false;

        var write = RunAsync();

        Assert.True(commands.IsBusy);
        var idle = commands.WhenIdleAsync();
        Assert.False(idle.IsCompleted);
        Assert.False(written);

        release.SetResult();
        await idle.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.True(written);
        Assert.False(commands.IsBusy);
        await Task.WhenAll(holder, write);

        async Task RunAsync()
        {
            using var command = commands.Begin();
            await session.RunMutatingAsync(_ =>
            {
                written = true;
                return Task.CompletedTask;
            });
        }
    }
}
