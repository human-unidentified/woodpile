using Woodpile.Git.Running;
using Woodpile.Platform.Processes;

namespace Woodpile.Tests.Platform;

[Trait("Category", "Integration")]
public sealed class ProcessRunnerTests
{
    [Fact]
    public async Task RunAsync_CancelledToken_ThrowsOperationCanceledException()
    {
        var request = await CreateRequestAsync("--version");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new ProcessRunner().RunAsync(request, cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task StreamAsync_SplitsOutputAndReportsExit()
    {
        var request = await CreateRequestAsync("--version");
        ProcessResult? exited = null;

        var lines = new List<string>();
        await foreach (var line in new ProcessRunner().StreamAsync(request, ' ', result => exited = result))
        {
            lines.Add(line);
        }

        Assert.StartsWith("git", lines[0]);
        Assert.Equal(0, exited?.ExitCode);
    }

    private static async Task<ProcessRequest> CreateRequestAsync(string argument)
    {
        var location = await new GitLocator().LocateAsync();
        return new ProcessRequest(location.ExecutablePath, [argument], Path.GetTempPath());
    }
}
