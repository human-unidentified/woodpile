using Woodpile.Core.Git;
using Woodpile.Core.Infra;

namespace Woodpile.Core.Tests.Infra;

public sealed class ProcessRunnerTests
{
    [Fact]
    public async Task RunAsync_Success_ReturnsOutputAndExitCode()
    {
        var request = await CreateRequestAsync("--version");

        var result = await new ProcessRunner().RunAsync(request);

        Assert.Equal(0, result.ExitCode);
        Assert.StartsWith("git version", result.StandardOutput);
        Assert.Empty(result.StandardError);
        Assert.True(result.Duration > TimeSpan.Zero);
    }

    [Fact]
    public async Task RunAsync_NonZeroExit_ReturnsExitCodeAndStandardError()
    {
        var request = await CreateRequestAsync("--no-such-option");

        var result = await new ProcessRunner().RunAsync(request);

        Assert.NotEqual(0, result.ExitCode);
        Assert.NotEmpty(result.StandardError);
    }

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
