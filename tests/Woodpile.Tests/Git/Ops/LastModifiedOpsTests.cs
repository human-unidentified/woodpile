using System.Text;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.Tests.Git.Ops;

public sealed class LastModifiedOpsTests
{
    private const string Oid = "0123456789012345678901234567890123456789";

    [Fact]
    public async Task MissingMetadataFailsInsteadOfReturningAFalseDate()
    {
        var calls = 0;
        var ops = new LastModifiedOps(new GitRunner("git"))
        {
            RunForTests = async (_, arguments, stream, token) =>
            {
                calls++;
                if (arguments[0] == "last-modified")
                {
                    await stream.WriteAsync(Encoding.UTF8.GetBytes($"{Oid}\ta\0{Oid}\tb\0"), token);
                }
            },
        };
        await Assert.ThrowsAsync<InvalidDataException>(() => ops.ReadAsync(".", Oid, string.Empty, TestContext.Current.CancellationToken));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task CancellationInterruptsMetadataPhase()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ops = new LastModifiedOps(new GitRunner("git"))
        {
            RunForTests = async (_, arguments, stream, token) =>
            {
                if (arguments[0] == "last-modified")
                {
                    await stream.WriteAsync(Encoding.UTF8.GetBytes($"{Oid}\ta\0"), token);
                }
                else
                {
                    started.SetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
            },
        };
        using var source = new CancellationTokenSource();
        var operation = ops.ReadAsync(".", Oid, string.Empty, source.Token);
        await started.Task;
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
    }

    [Fact]
    public async Task TruncatedFolderOutputFails()
    {
        var ops = new LastModifiedOps(new GitRunner("git"))
        {
            RunForTests = async (_, _, stream, token) =>
                await stream.WriteAsync(Encoding.UTF8.GetBytes($"{Oid}\ta"), token),
        };
        await Assert.ThrowsAsync<InvalidDataException>(() => ops.ReadAsync(".", Oid, string.Empty, TestContext.Current.CancellationToken));
    }
}
