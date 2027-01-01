using System.Diagnostics;
using System.Text.Json;
using Woodpile.Platform.Instances;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Platform;

/// <summary>Real Woodpile.exe copies. The lock is held by one process while another one runs.</summary>
[Trait("Category", "Integration")]
public sealed class SingleInstanceGitTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Status_WithAHeldLock_StillWorksFromAPortableCopy()
    {
        var (executable, folder, settings) = CopyPortableApp();
        SingleInstance? holder = null;
        try
        {
            holder = SingleInstance.TryAcquire(settings).Instance;
            Assert.NotNull(holder);

            using var repo = new TempRepo();
            using var process = Start(executable, ["status", "held lock text"], repo.RepoPath);
            var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(Limit, TestContext.Current.CancellationToken);

            Assert.True(process.ExitCode == 0, $"{await output} {await error}");
            using var metadata = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(repo.RepoPath, ".git", "woodpile.json")));
            Assert.Equal("held lock text", metadata.RootElement.GetProperty("status").GetString());
        }
        finally
        {
            holder?.Dispose();
            TestDirectory.Delete(folder);
        }
    }

    [Fact]
    public async Task KilledHolder_TheLockIsFreeAgain()
    {
        // The real app window needs a window system. The Windows check runs it with one.
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var (_, folder, settings) = CopyPortableApp();
        Process? process = null;
        try
        {
            process = Start(Path.Combine(folder, Path.GetFileName(AppExecutableLocator.Locate())), [], folder);

            var acquired = WaitUntil(() =>
            {
                if (process.HasExited)
                {
                    return false;
                }

                var attempt = SingleInstance.TryAcquire(settings);
                if (attempt.Instance is { } instance)
                {
                    instance.Dispose();
                    return false;
                }

                return attempt.Status == SingleInstanceStatus.AlreadyRunning;
            });
            Assert.True(acquired, "The started copy did not take the lock.");

            process.Kill();
            await process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(Limit, TestContext.Current.CancellationToken);

            var free = WaitUntil(() =>
            {
                var attempt = SingleInstance.TryAcquire(settings);
                if (attempt.Instance is { } instance)
                {
                    instance.Dispose();
                    return true;
                }

                return false;
            });
            Assert.True(free, "The lock stayed taken after the holder was killed.");
        }
        finally
        {
            if (process is { HasExited: false })
            {
                process.Kill();
                process.WaitForExit();
            }

            process?.Dispose();
            TestDirectory.Delete(folder);
        }
    }

    private static bool WaitUntil(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < Limit)
        {
            if (condition())
            {
                return true;
            }

            Thread.Sleep(100);
        }

        return false;
    }

    private static Process Start(string executable, string[] arguments, string workingDirectory)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                executable,
                File.GetUnixFileMode(executable) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        }

        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        return Process.Start(info)!;
    }

    private static (string Executable, string Folder, string SettingsPath) CopyPortableApp()
    {
        var executable = AppExecutableLocator.Locate();
        var source = Path.GetDirectoryName(executable)!;
        var folder = Directory.CreateTempSubdirectory("woodpile-single-app-").FullName;
        TempRepo.CopyDirectory(source, folder);
        var copiedData = Path.Combine(folder, "data");
        if (Directory.Exists(copiedData))
        {
            TestDirectory.Delete(copiedData);
        }

        File.WriteAllText(Path.Combine(folder, "portable.flag"), string.Empty);
        var copiedExecutable = Path.Combine(folder, Path.GetFileName(executable));
        return (copiedExecutable, folder, Path.Combine(folder, "data", "settings.json"));
    }
}
