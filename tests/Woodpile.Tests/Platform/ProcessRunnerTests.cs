using Woodpile.Git.Running;
using Woodpile.Platform.Processes;

using Woodpile.Tests.Fixtures;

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
    public async Task RunAsync_KillOnCancelFalse_CancelAfterStart_ReturnsRealResult()
    {
        var git = (await new GitLocator().LocateAsync()).ExecutablePath;
        var request = new ProcessRequest(git, ["-c", "alias.wait=!sleep 2; echo done; exit 3", "wait"], Path.GetTempPath())
        {
            KillOnCancel = false,
        };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        var result = await new ProcessRunner().RunAsync(request, cancellationToken: cancellation.Token);

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("done", result.StandardOutput);
    }

    [Fact]
    public async Task RunAsync_KillOnCancelFalse_CancelledBeforeStart_DoesNotStart()
    {
        var git = (await new GitLocator().LocateAsync()).ExecutablePath;
        var folder = Directory.CreateTempSubdirectory("woodpile-killoncancel-").FullName;
        try
        {
            var request = new ProcessRequest(git, ["-c", "alias.mark=!echo x > marker.txt", "mark"], folder)
            {
                KillOnCancel = false,
            };
            using var cancellation = new CancellationTokenSource();
            await cancellation.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => new ProcessRunner().RunAsync(request, cancellationToken: cancellation.Token));

            Assert.False(File.Exists(Path.Combine(folder, "marker.txt")));
        }
        finally
        {
            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public async Task RunAsync_KillOnCancelTrue_CancelAfterStart_Throws()
    {
        var git = (await new GitLocator().LocateAsync()).ExecutablePath;
        var request = new ProcessRequest(git, ["-c", "alias.wait=!sleep 5", "wait"], Path.GetTempPath());
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var watch = System.Diagnostics.Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new ProcessRunner().RunAsync(request, cancellationToken: cancellation.Token));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(4));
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

    [Fact]
    public async Task RunToStreamAsync_WritesRawOutputToStream()
    {
        var request = await CreateRequestAsync("--version");
        using var destination = new MemoryStream();

        var result = await new ProcessRunner().RunToStreamAsync(request, destination);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(string.Empty, result.StandardOutput);
        Assert.StartsWith("git version", System.Text.Encoding.UTF8.GetString(destination.ToArray()));
    }

    [Fact]
    public async Task RunToStreamAsync_CancelledToken_ThrowsOperationCanceledException()
    {
        var request = await CreateRequestAsync("--version");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new ProcessRunner().RunToStreamAsync(request, new MemoryStream(), cancellation.Token));
    }

    private static async Task<ProcessRequest> CreateRequestAsync(string argument)
    {
        var location = await new GitLocator().LocateAsync();
        return new ProcessRequest(location.ExecutablePath, [argument], Path.GetTempPath());
    }
}
