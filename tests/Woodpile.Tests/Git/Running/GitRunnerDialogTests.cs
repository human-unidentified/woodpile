using System.Text;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Running;

[Trait("Category", "Integration")]
public sealed class GitRunnerDialogTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly TempRepo _repo = new();
    private readonly MemoryCommandLog _log = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task Cancel_EndsATalkThatWaitsForAnAnswer()
    {
        using var cancellation = new CancellationTokenSource();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = RunAsync(
            async (_, output, token) =>
            {
                // Git answers a question only, so this read gets nothing.
                var read = output.ReadAsync(new byte[16], token).AsTask();
                waiting.SetResult();
                await read;
            },
            cancellation.Token);
        await waiting.Task.WaitAsync(Limit, TestContext.Current.CancellationToken);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(Limit, TestContext.Current.CancellationToken));
        Assert.Equal("Cancelled", Assert.Single(_log.Entries).Error);
    }

    [Fact]
    public async Task GitThatDiesInTheTalk_GivesItsError()
    {
        // Git stops with an error at a command that it does not know.
        var run = RunAsync(async (input, output, token) =>
            {
                await input.WriteAsync(Encoding.ASCII.GetBytes("nonsense\n"), token);
                await input.FlushAsync(token);
                var buffer = new byte[16];
                await output.ReadExactlyAsync(buffer, token);
            }, TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<GitException>(() => run.WaitAsync(Limit, TestContext.Current.CancellationToken));

        Assert.Equal(128, error.ExitCode);
    }

    private Task RunAsync(Func<Stream, Stream, CancellationToken, Task> talk, CancellationToken cancellationToken) =>
        new GitRunner(_repo.Runner.ExecutablePath, _log).RunDialogAsync(
            _repo.RepoPath, ["cat-file", "--batch-command"], talk, new GitOptions(), cancellationToken);
}
