using System.Diagnostics;
using System.Globalization;
using Woodpile.Platform.Instances;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Platform;

public sealed class SingleInstanceTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    [Fact]
    public void SecondAcquire_GetsNoLock()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-single-").FullName;
        SingleInstance? first = null;
        try
        {
            var settings = SettingsPath(folder);
            var acquired = SingleInstance.TryAcquire(settings);
            first = acquired.Instance;

            Assert.Equal(SingleInstanceStatus.Acquired, acquired.Status);
            Assert.NotNull(first);
            Assert.True(File.Exists(Path.Combine(folder, "instance.lock")));

            var second = SingleInstance.TryAcquire(settings);
            Assert.Equal(SingleInstanceStatus.AlreadyRunning, second.Status);
            Assert.Null(second.Instance);
        }
        finally
        {
            first?.Dispose();
            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public void Dispose_FreesTheLockAndKeepsTheLockFile()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-single-").FullName;
        try
        {
            var settings = SettingsPath(folder);
            var first = SingleInstance.TryAcquire(settings).Instance;
            Assert.NotNull(first);
            first.Dispose();
            first.Dispose();

            Assert.True(File.Exists(Path.Combine(folder, "instance.lock")));
            var again = SingleInstance.TryAcquire(settings);
            Assert.Equal(SingleInstanceStatus.Acquired, again.Status);
            again.Instance?.Dispose();
        }
        finally
        {
            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public void ReadOnlyLockFile_StillLocksOutTheSecondAcquirer()
    {
        // Root can write a read-only file anyway, so the fallback path cannot be exercised there.
        if (!OperatingSystem.IsWindows() && string.Equals(Environment.UserName, "root", StringComparison.Ordinal))
        {
            return;
        }

        var folder = Directory.CreateTempSubdirectory("woodpile-single-").FullName;
        SingleInstance? first = null;
        try
        {
            var settings = SettingsPath(folder);
            var lockPath = Path.Combine(folder, "instance.lock");
            File.WriteAllText(lockPath, string.Empty);
            if (OperatingSystem.IsWindows())
            {
                File.SetAttributes(lockPath, FileAttributes.ReadOnly);
            }
            else
            {
                File.SetUnixFileMode(lockPath, UnixFileMode.UserRead);
            }

            // A lock needs only share denial, not writability: the settings folder stays writable,
            // so this holder must still publish and exclude others.
            var acquired = SingleInstance.TryAcquire(settings);
            first = acquired.Instance;
            Assert.Equal(SingleInstanceStatus.Acquired, acquired.Status);
            Assert.NotNull(first);
            first.Publish((_, _) => Task.FromResult<string?>("ok"));
            Assert.True(File.Exists(Path.Combine(folder, "instance.txt")));

            var second = SingleInstance.TryAcquire(settings);
            Assert.Equal(SingleInstanceStatus.AlreadyRunning, second.Status);
            Assert.Null(second.Instance);
        }
        finally
        {
            first?.Dispose();
            var lockPath = Path.Combine(folder, "instance.lock");
            if (File.Exists(lockPath) && OperatingSystem.IsWindows())
            {
                File.SetAttributes(lockPath, FileAttributes.Normal);
            }

            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public void TwoSettingsFolders_DoNotBlockEachOther()
    {
        var firstFolder = Directory.CreateTempSubdirectory("woodpile-single-").FullName;
        var secondFolder = Directory.CreateTempSubdirectory("woodpile-single-").FullName;
        SingleInstance? first = null;
        SingleInstance? second = null;
        try
        {
            first = SingleInstance.TryAcquire(SettingsPath(firstFolder)).Instance;
            second = SingleInstance.TryAcquire(SettingsPath(secondFolder)).Instance;

            Assert.NotNull(first);
            Assert.NotNull(second);
        }
        finally
        {
            first?.Dispose();
            second?.Dispose();
            TestDirectory.Delete(firstFolder);
            TestDirectory.Delete(secondFolder);
        }
    }

    [Fact]
    public async Task Message_WithSpacesAndCyrillic_ArrivesAndIsAnswered()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-single-").FullName;
        SingleInstance? holder = null;
        try
        {
            var settings = SettingsPath(folder);
            holder = SingleInstance.TryAcquire(settings).Instance;
            Assert.NotNull(holder);
            var messages = new List<string>();
            holder.Publish((message, _) =>
            {
                lock (messages)
                {
                    messages.Add(message);
                }

                return Task.FromResult<string?>("ok");
            });

            var target = Path.Combine(folder, "моя папка с пробелами");
            var opened = await SingleInstance.WaitForFirstInstanceAsync(settings, target, TimeSpan.FromSeconds(10), cancellationToken: TestContext.Current.CancellationToken).WaitAsync(Limit, TestContext.Current.CancellationToken);
            Assert.Equal(SingleInstanceWaitStatus.Sent, opened.Status);

            var activated = await SingleInstance.WaitForFirstInstanceAsync(settings, null, TimeSpan.FromSeconds(10), cancellationToken: TestContext.Current.CancellationToken).WaitAsync(Limit, TestContext.Current.CancellationToken);
            Assert.Equal(SingleInstanceWaitStatus.Sent, activated.Status);

            List<string> received;
            lock (messages)
            {
                received = messages.ToList();
            }

            Assert.Equal(["open\0" + target, "activate"], received);
        }
        finally
        {
            holder?.Dispose();
            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public async Task StaleAddressFile_DoesNotStopAStart()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-single-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "instance.txt"), "gone-pipe\nold-token\n999999\n");
            var result = await SingleInstance.WaitForFirstInstanceAsync(SettingsPath(folder), null, TimeSpan.FromSeconds(5), cancellationToken: TestContext.Current.CancellationToken).WaitAsync(Limit, TestContext.Current.CancellationToken);

            Assert.Equal(SingleInstanceWaitStatus.Acquired, result.Status);
            result.Instance?.Dispose();
        }
        finally
        {
            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public async Task HandlerThatNeverAnswers_EndsWithNoAnswerAtTheLimit()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-single-").FullName;
        SingleInstance? holder = null;
        try
        {
            var settings = SettingsPath(folder);
            holder = SingleInstance.TryAcquire(settings).Instance;
            Assert.NotNull(holder);
            holder.Publish(async (_, token) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return "ok";
            });

            var watch = Stopwatch.StartNew();
            var result = await SingleInstance.WaitForFirstInstanceAsync(settings, null, TimeSpan.FromMilliseconds(700), cancellationToken: TestContext.Current.CancellationToken).WaitAsync(Limit, TestContext.Current.CancellationToken);
            watch.Stop();

            Assert.Equal(SingleInstanceWaitStatus.NoAnswer, result.Status);
            Assert.True(
                watch.Elapsed >= TimeSpan.FromMilliseconds(500) && watch.Elapsed < SingleInstance.DefaultTimeout,
                $"Took {watch.Elapsed}.");
        }
        finally
        {
            holder?.Dispose();
            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public async Task WrongTokenInTheAddressFile_HandlerIsNotAskedAndTheAnswerIsNoAnswer()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-single-").FullName;
        SingleInstance? holder = null;
        try
        {
            var settings = SettingsPath(folder);
            holder = SingleInstance.TryAcquire(settings).Instance;
            Assert.NotNull(holder);
            var asked = 0;
            holder.Publish((_, _) =>
            {
                asked++;
                return Task.FromResult<string?>("ok");
            });

            var address = Path.Combine(folder, "instance.txt");
            var lines = (await File.ReadAllTextAsync(address, TestContext.Current.CancellationToken)).Split('\n');
            lines[1] = "wrong-token";
            await File.WriteAllTextAsync(address, string.Join('\n', lines), TestContext.Current.CancellationToken);

            var result = await SingleInstance.WaitForFirstInstanceAsync(settings, null, TimeSpan.FromMilliseconds(700), cancellationToken: TestContext.Current.CancellationToken).WaitAsync(Limit, TestContext.Current.CancellationToken);

            Assert.Equal(SingleInstanceWaitStatus.NoAnswer, result.Status);
            Assert.Equal(0, asked);
        }
        finally
        {
            holder?.Dispose();
            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public void Publish_WritesPipeTokenAndProcessIdAndUserOnlyOnUnix()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-single-").FullName;
        SingleInstance? holder = null;
        try
        {
            holder = SingleInstance.TryAcquire(SettingsPath(folder)).Instance;
            Assert.NotNull(holder);
            holder.Publish((_, _) => Task.FromResult<string?>("ok"));

            var address = Path.Combine(folder, "instance.txt");
            var lines = File.ReadAllText(address).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(3, lines.Length);
            Assert.False(string.IsNullOrWhiteSpace(lines[0]));
            Assert.False(string.IsNullOrWhiteSpace(lines[1]));
            Assert.Equal(Environment.ProcessId.ToString(CultureInfo.InvariantCulture), lines[2]);
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(address));
            }
        }
        finally
        {
            holder?.Dispose();
            TestDirectory.Delete(folder);
        }
    }

    private static string SettingsPath(string folder) => Path.Combine(folder, "settings.json");
}
