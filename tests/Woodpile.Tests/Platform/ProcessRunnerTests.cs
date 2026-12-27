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

    [Fact]
    public async Task RunToStreamAsync_CappedStandardError_KeepsPrefixAndDrains()
    {
        var request = await CreateStderrRequestAsync(5000);
        using var destination = new MemoryStream();

        var result = await new ProcessRunner().RunToStreamAsync(request, destination, 64);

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

        var result = await new ProcessRunner().RunToStreamAsync(request, destination, 0);

        Assert.Equal(0, result.ExitCode);
        Assert.True(result.StandardErrorTruncated);
        Assert.Equal(string.Empty, result.StandardError);
    }

    [Fact]
    public async Task RunToStreamAsync_StandardErrorWithinLimit_IsNotTruncated()
    {
        var request = await CreateStderrRequestAsync(10);
        using var destination = new MemoryStream();

        var result = await new ProcessRunner().RunToStreamAsync(request, destination, 100);

        Assert.Equal(0, result.ExitCode);
        Assert.False(result.StandardErrorTruncated);
        Assert.Equal(string.Concat(Enumerable.Repeat("error\n", 1)) + "erro", result.StandardError);
    }

    [Fact]
    public async Task RunToStreamAsync_NegativeStandardErrorLimit_Throws()
    {
        var request = await CreateRequestAsync("--version");

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => new ProcessRunner().RunToStreamAsync(request, new MemoryStream(), -1));
    }

    [Fact]
    public async Task RunToStreamAsync_ThrowingDestination_KillsProcessAndObservesStreams()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-processrunner-").FullName;
        try
        {
            var git = (await new GitLocator().LocateAsync()).ExecutablePath;
            var request = new ProcessRequest(
                git,
                ["-c", "alias.fail=!echo $$ > pid; echo first; sleep 10; echo done > marker", "fail"],
                folder);
            var watch = System.Diagnostics.Stopwatch.StartNew();

            await Assert.ThrowsAsync<IOException>(
                () => new ProcessRunner().RunToStreamAsync(request, new ThrowOnWriteStream(), 1024));

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
            await WaitForProcessExitAsync(await ReadPidAsync(folder));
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
            var git = (await new GitLocator().LocateAsync()).ExecutablePath;
            var request = new ProcessRequest(
                git,
                ["-c", "alias.wait=!echo $$ > pid; echo first; sleep 10; echo done > marker", "wait"],
                folder);
            using var cancellation = new CancellationTokenSource();
            var watch = System.Diagnostics.Stopwatch.StartNew();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => new ProcessRunner().RunToStreamAsync(
                    request,
                    new CancelOnWriteStream(cancellation),
                    1024,
                    cancellation.Token));

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
            await WaitForProcessExitAsync(await ReadPidAsync(folder));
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
            var git = (await new GitLocator().LocateAsync()).ExecutablePath;
            var request = new ProcessRequest(
                git,
                ["-c", "alias.mark=!echo x > marker", "mark"],
                folder);

            await Assert.ThrowsAsync<ArgumentException>(
                () => new ProcessRunner().RunToStreamAsync(request, new ReadOnlyStream(), 1024));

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
            var git = (await new GitLocator().LocateAsync()).ExecutablePath;
            var request = new ProcessRequest(
                git,
                ["-c", "alias.fail=!echo $$ > pid; echo first; sleep 10; echo done > marker", "fail"],
                folder);
            var destination = new SyncThrowOnWriteStream();
            var watch = System.Diagnostics.Stopwatch.StartNew();

            var exception = await Assert.ThrowsAsync<IOException>(
                () => new ProcessRunner().RunToStreamAsync(request, destination, 1024));

            Assert.Equal("Destination failed.", exception.Message);
            Assert.False(destination.Disposed);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
            await WaitForProcessExitAsync(await ReadPidAsync(folder));
            Assert.False(File.Exists(Path.Combine(folder, "marker")));
        }
        finally
        {
            TestDirectory.Delete(folder);
        }
    }

    private static async Task<ProcessRequest> CreateRequestAsync(string argument)
    {
        var location = await new GitLocator().LocateAsync();
        return new ProcessRequest(location.ExecutablePath, [argument], Path.GetTempPath());
    }

    private static async Task<ProcessRequest> CreateStderrRequestAsync(int bytes)
    {
        var location = await new GitLocator().LocateAsync();
        var command = $"!yes error | head -c {bytes} >&2; exit 0";
        return new ProcessRequest(location.ExecutablePath, ["-c", $"alias.stderr={command}", "stderr"], Path.GetTempPath());
    }

    private static async Task<int> ReadPidAsync(string folder)
    {
        var path = Path.Combine(folder, "pid");
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!File.Exists(path))
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("The helper shell did not start.");
            }

            await Task.Delay(10);
        }

        return int.Parse(File.ReadAllText(path).Trim(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task WaitForProcessExitAsync(int pid)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            bool alive;
            try
            {
                using var process = System.Diagnostics.Process.GetProcessById(pid);
                alive = !process.HasExited;
            }
            catch (ArgumentException)
            {
                alive = false;
            }

            if (!alive)
            {
                return;
            }

            if (DateTime.UtcNow >= deadline)
            {
                Assert.Fail($"Process {pid} is still alive.");
            }

            await Task.Delay(10);
        }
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
