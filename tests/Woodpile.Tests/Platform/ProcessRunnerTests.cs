using Woodpile.Git.Running;
using Woodpile.Platform.Processes;

using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Platform;

[Trait("Category", "Integration")]
public sealed class ProcessRunnerTests
{
    [Fact]
    public async Task RunAsync_OutputOnBothStreams_CallsTheCallbackOneAtATime()
    {
        var request = await CreateRequestAsync("-c", "alias.both=!echo out; echo err >&2", "both");
        var token = TestContext.Current.CancellationToken;
        using var secondCall = new ManualResetEventSlim();
        var calls = 0;
        var inside = 0;
        var overlapped = false;

        await new ProcessRunner().RunAsync(
            request,
            _ =>
            {
                if (Interlocked.Increment(ref inside) > 1)
                {
                    overlapped = true;
                    secondCall.Set();
                }
                else if (Interlocked.Increment(ref calls) == 1)
                {
                    // Holds the first call open, so that the other reader can arrive.
                    secondCall.Wait(TimeSpan.FromMilliseconds(500), token);
                }

                Interlocked.Decrement(ref inside);
            },
            token);

        Assert.False(overlapped);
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
    public async Task RunAsync_KillOnCancelFalse_CancelAfterStart_ReturnsRealResult()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-processrunner-").FullName;
        try
        {
            var git = (await new GitLocator().LocateAsync(cancellationToken: TestContext.Current.CancellationToken)).ExecutablePath;
            var probe = new ShellPidProbe(folder);
            var request = new ProcessRequest(git, ["-c", ShellPidProbe.Alias("wait", "echo done; exit 3"), "wait"], folder)
            {
                KillOnCancel = false,
            };
            using var cancellation = new CancellationTokenSource();

            var run = new ProcessRunner().RunAsync(request, cancellationToken: cancellation.Token);
            await probe.WaitForProcessAsync();
            await cancellation.CancelAsync();
            probe.Release();
            var result = await run;

            Assert.Equal(3, result.ExitCode);
            Assert.Contains("done", result.StandardOutput);
        }
        finally
        {
            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public async Task RunAsync_KillOnCancelFalse_CancelledBeforeStart_DoesNotStart()
    {
        var git = (await new GitLocator().LocateAsync(cancellationToken: TestContext.Current.CancellationToken)).ExecutablePath;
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
        var folder = Directory.CreateTempSubdirectory("woodpile-processrunner-").FullName;
        try
        {
            var git = (await new GitLocator().LocateAsync(cancellationToken: TestContext.Current.CancellationToken)).ExecutablePath;
            var probe = new ShellPidProbe(folder);
            var request = new ProcessRequest(git, ["-c", ShellPidProbe.Alias("wait", ShellPidProbe.Block), "wait"], folder);
            using var cancellation = new CancellationTokenSource();

            var run = new ProcessRunner().RunAsync(request, cancellationToken: cancellation.Token);
            await probe.WaitForProcessAsync();
            await cancellation.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ShellPidProbe.WaitForEndAsync(run));
            await probe.WaitForExitAsync();
        }
        finally
        {
            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public async Task StreamAsync_SplitsOutputAndReportsExit()
    {
        var request = await CreateRequestAsync("--version");
        ProcessResult? exited = null;

        var lines = new List<string>();
        await foreach (var line in new ProcessRunner().StreamAsync(request, ' ', result => exited = result, cancellationToken: TestContext.Current.CancellationToken))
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

        var result = await new ProcessRunner().RunToStreamAsync(request, destination, TestContext.Current.CancellationToken);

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

    [Fact]
    public async Task RunToStreamAsync_CappedStandardError_KeepsPrefixAndDrains()
    {
        var request = await CreateStderrRequestAsync(5000);
        using var destination = new MemoryStream();

        var result = await new ProcessRunner().RunToStreamAsync(request, destination, 64, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.True(result.StandardErrorTruncated);
        Assert.Equal(string.Concat(Enumerable.Repeat("error\n", 10)) + "erro", result.StandardError);
        destination.WriteByte(1);
        Assert.True(destination.Length > 0);
    }

    [Fact]
    public async Task RunToStreamAsync_ZeroLimit_DrainsStandardError()
    {
        var request = await CreateStderrRequestAsync(5000);
        using var destination = new MemoryStream();

        var result = await new ProcessRunner().RunToStreamAsync(request, destination, 0, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.True(result.StandardErrorTruncated);
        Assert.Equal(string.Empty, result.StandardError);
    }

    [Fact]
    public async Task RunToStreamAsync_StandardErrorWithinLimit_IsNotTruncated()
    {
        var request = await CreateStderrRequestAsync(10);
        using var destination = new MemoryStream();

        var result = await new ProcessRunner().RunToStreamAsync(request, destination, 100, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.False(result.StandardErrorTruncated);
        Assert.Equal(string.Concat(Enumerable.Repeat("error\n", 1)) + "erro", result.StandardError);
    }

    [Fact]
    public async Task RunToStreamAsync_NegativeStandardErrorLimit_Throws()
    {
        var request = await CreateRequestAsync("--version");

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => new ProcessRunner().RunToStreamAsync(request, new MemoryStream(), -1, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RunToStreamAsync_ThrowingDestination_KillsProcessAndObservesStreams()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-processrunner-").FullName;
        try
        {
            var git = (await new GitLocator().LocateAsync(cancellationToken: TestContext.Current.CancellationToken)).ExecutablePath;
            var probe = new ShellPidProbe(folder);
            var request = new ProcessRequest(
                git,
                ["-c", ShellPidProbe.Alias("fail", $"echo first; {ShellPidProbe.Block}; echo done > marker"), "fail"],
                folder);

            var run = new ProcessRunner().RunToStreamAsync(request, new ThrowOnWriteStream(), 1024, TestContext.Current.CancellationToken);
            await probe.WaitForProcessAsync();
            probe.Release();
            await Assert.ThrowsAsync<IOException>(() => ShellPidProbe.WaitForEndAsync(run));

            await probe.WaitForExitAsync();
            Assert.False(File.Exists(Path.Combine(folder, "marker")));
        }
        finally
        {
            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public async Task RunToStreamAsync_CancelAfterStart_KillsProcessAndObservesStreams()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-processrunner-").FullName;
        try
        {
            var git = (await new GitLocator().LocateAsync(cancellationToken: TestContext.Current.CancellationToken)).ExecutablePath;
            var probe = new ShellPidProbe(folder);
            var request = new ProcessRequest(
                git,
                ["-c", ShellPidProbe.Alias("wait", $"echo first; {ShellPidProbe.Block}; echo done > marker"), "wait"],
                folder);
            using var cancellation = new CancellationTokenSource();

            var run = new ProcessRunner().RunToStreamAsync(
                request,
                new CancelOnWriteStream(cancellation),
                1024,
                cancellation.Token);
            await probe.WaitForProcessAsync();
            probe.Release();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ShellPidProbe.WaitForEndAsync(run));

            await probe.WaitForExitAsync();
            Assert.False(File.Exists(Path.Combine(folder, "marker")));
        }
        finally
        {
            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public async Task RunToStreamAsync_DestinationNotWritable_DoesNotStartProcess()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-processrunner-").FullName;
        try
        {
            var git = (await new GitLocator().LocateAsync(cancellationToken: TestContext.Current.CancellationToken)).ExecutablePath;
            var request = new ProcessRequest(
                git,
                ["-c", "alias.mark=!echo x > marker", "mark"],
                folder);

            await Assert.ThrowsAsync<ArgumentException>(
                () => new ProcessRunner().RunToStreamAsync(request, new ReadOnlyStream(), 1024, TestContext.Current.CancellationToken));

            Assert.False(File.Exists(Path.Combine(folder, "marker")));
        }
        finally
        {
            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public async Task RunToStreamAsync_SynchronousDestinationThrow_KillsProcessAndObservesStreams()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-processrunner-").FullName;
        try
        {
            var git = (await new GitLocator().LocateAsync(cancellationToken: TestContext.Current.CancellationToken)).ExecutablePath;
            var probe = new ShellPidProbe(folder);
            var request = new ProcessRequest(
                git,
                ["-c", ShellPidProbe.Alias("fail", $"echo first; {ShellPidProbe.Block}; echo done > marker"), "fail"],
                folder);
            var destination = new SyncThrowOnWriteStream();

            var run = new ProcessRunner().RunToStreamAsync(request, destination, 1024, TestContext.Current.CancellationToken);
            await probe.WaitForProcessAsync();
            probe.Release();
            var exception = await Assert.ThrowsAsync<IOException>(() => ShellPidProbe.WaitForEndAsync(run));

            Assert.Equal("Destination failed.", exception.Message);
            Assert.False(destination.Disposed);
            await probe.WaitForExitAsync();
            Assert.False(File.Exists(Path.Combine(folder, "marker")));
        }
        finally
        {
            TestDirectory.Delete(folder);
        }
    }

    private static async Task<ProcessRequest> CreateRequestAsync(params string[] arguments)
    {
        var location = await new GitLocator().LocateAsync();
        return new ProcessRequest(location.ExecutablePath, arguments, Path.GetTempPath());
    }

    private static async Task<ProcessRequest> CreateStderrRequestAsync(int bytes)
    {
        var location = await new GitLocator().LocateAsync();
        var command = $"!yes error | head -c {bytes} >&2; exit 0";
        return new ProcessRequest(location.ExecutablePath, ["-c", $"alias.stderr={command}", "stderr"], Path.GetTempPath());
    }

    private sealed class ThrowOnWriteStream : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("Destination failed.");

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException(new IOException("Destination failed."));
    }

    private sealed class ReadOnlyStream : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException(new NotSupportedException());
    }

    private sealed class SyncThrowOnWriteStream : Stream
    {
        public bool Disposed { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("Destination failed.");

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            throw new IOException("Destination failed.");

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new IOException("Destination failed.");

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class CancelOnWriteStream : Stream
    {
        private readonly CancellationTokenSource _cancellation;

        public CancelOnWriteStream(CancellationTokenSource cancellation)
        {
            _cancellation = cancellation;
        }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => _cancellation.Cancel();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _cancellation.Cancel();
            return ValueTask.CompletedTask;
        }
    }
}
