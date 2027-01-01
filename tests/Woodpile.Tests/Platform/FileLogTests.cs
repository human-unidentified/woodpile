using System.Diagnostics;
using Woodpile.Platform.Logging;

using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Platform;

public sealed class FileLogTests : IDisposable
{
    private readonly string _tempDirectory;

    public FileLogTests()
    {
        _tempDirectory = Directory.CreateTempSubdirectory("woodpile-filelog-").FullName;
    }

    [Fact]
    public void Log_WritesDailyLineAndMasksCredentials()
    {
        var now = new DateTimeOffset(2026, 12, 18, 10, 11, 12, 345, TimeSpan.Zero);
        var log = new FileLog(Path.Combine(_tempDirectory, "logs"), clock: () => now);

        log.Info("repo", "hello");
        log.Log(new CommandLogEntry(
            "git",
            ["fetch", "https://user:pass@example.com/repo.git"],
            @"C:\repo",
            TimeSpan.FromMilliseconds(42),
            0,
            null,
            "repo"));
        log.Log(new CommandLogEntry(
            "git",
            ["push", "ssh://token@example.com/repo.git"],
            @"C:\repo",
            TimeSpan.FromMilliseconds(7),
            128,
            "fatal: https://admin:secret@example.com/repo.git denied",
            "repo"));

        var path = log.CurrentLogPath;
        var lines = File.ReadAllLines(path);
        Assert.Equal(3, lines.Length);
        Assert.Contains("2026-12-18 10:11:12.345 | INFO | repo | hello", lines[0]);
        Assert.Contains("| INFO | repo | git fetch https://***@example.com/repo.git", lines[1]);
        Assert.Contains(@"cwd=C:\repo", lines[1]);
        Assert.Contains("duration=42ms", lines[1]);
        Assert.Contains("exit=0", lines[1]);
        Assert.Contains("| ERROR | repo | git push ssh://***@example.com/repo.git", lines[2]);
        Assert.Contains("exit=128", lines[2]);
        Assert.Contains("stderr=fatal: https://***@example.com/repo.git denied", lines[2]);
        Assert.DoesNotContain("pass@", File.ReadAllText(path));
        Assert.DoesNotContain("secret@", File.ReadAllText(path));
    }

    [Fact]
    public void Log_PrunesFilesOlderThanRetention()
    {
        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        var logs = Path.Combine(_tempDirectory, "logs");
        Directory.CreateDirectory(logs);
        var oldFile = Path.Combine(logs, "woodpile-2026-12-01.log");
        var edgeFile = Path.Combine(logs, "woodpile-2026-12-05.log");
        var recentFile = Path.Combine(logs, "woodpile-2026-12-17.log");
        File.WriteAllText(oldFile, "old");
        File.WriteAllText(edgeFile, "edge");
        File.WriteAllText(recentFile, "recent");
        var log = new FileLog(logs, clock: () => now);

        log.Info("app", "started");

        Assert.False(File.Exists(oldFile));
        Assert.True(File.Exists(edgeFile));
        Assert.True(File.Exists(recentFile));
        Assert.True(File.Exists(Path.Combine(logs, "woodpile-2026-12-18.log")));
    }

    [Fact]
    public void Constructor_PrunesOldFilesOnStartup()
    {
        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        var logs = Path.Combine(_tempDirectory, "logs");
        Directory.CreateDirectory(logs);
        var oldFile = Path.Combine(logs, "woodpile-2026-12-01.log");
        File.WriteAllText(oldFile, "old");

        _ = new FileLog(logs, clock: () => now);

        Assert.False(File.Exists(oldFile));
    }

    [Fact]
    public void Log_PrunesOldFilesOnlyOncePerDay()
    {
        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        var logs = Path.Combine(_tempDirectory, "logs");
        Directory.CreateDirectory(logs);
        var log = new FileLog(logs, clock: () => now);
        var oldFile = Path.Combine(logs, "woodpile-2026-12-01.log");
        File.WriteAllText(oldFile, "old");

        log.Info("app", "same day");
        log.Info("app", "same day again");
        Assert.True(File.Exists(oldFile));

        now = now.AddDays(1);
        log.Info("app", "next day");

        Assert.False(File.Exists(oldFile));
    }

    [Fact]
    public void MaskSecrets_MasksHttpAndSshUserInfo()
    {
        Assert.Equal(
            "https://***@example.com/a.git",
            FileLog.MaskSecrets("https://user:pass@example.com/a.git"));
        Assert.Equal(
            "http://***@example.com/a",
            FileLog.MaskSecrets("http://token@example.com/a"));
        Assert.Equal(
            "ssh://***@example.com/repo.git",
            FileLog.MaskSecrets("ssh://user:pass@example.com/repo.git"));
        Assert.Equal("git@github.com:user/repo.git", FileLog.MaskSecrets("git@github.com:user/repo.git"));
    }

    [Fact]
    public void Log_RaisesCommandLoggedEvent()
    {
        var log = new FileLog(Path.Combine(_tempDirectory, "logs"), clock: () => DateTimeOffset.Now);
        CommandLogEntry? received = null;
        log.CommandLogged += entry => received = entry;
        var entry = new CommandLogEntry("git", ["status"], _tempDirectory, TimeSpan.FromMilliseconds(3), 0, null, "repo");

        log.Log(entry);

        Assert.Same(entry, received);
    }

    [Fact]
    public async Task Log_KeepsEveryLineOfTwoWriters()
    {
        const int count = 1000;
        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        // The product drops a line when the file stays locked for 100 ms. A loaded machine can need longer.
        var wait = TimeSpan.FromSeconds(30);
        var first = new FileLog(_tempDirectory, clock: () => now) { WriteWait = wait };
        var second = new FileLog(_tempDirectory, clock: () => now) { WriteWait = wait };

        await Task.WhenAll(
            Task.Run(() => WriteLines(first, "first"), cancellationToken: TestContext.Current.CancellationToken),
            Task.Run(() => WriteLines(second, "second"), cancellationToken: TestContext.Current.CancellationToken));

        var lines = File.ReadAllLines(first.CurrentLogPath);
        Assert.Equal(count, lines.Count(line => line.Contains("| first |", StringComparison.Ordinal)));
        Assert.Equal(count, lines.Count(line => line.Contains("| second |", StringComparison.Ordinal)));

        static void WriteLines(FileLog log, string tab)
        {
            for (var i = 0; i < count; i++)
            {
                log.Info(tab, $"line {i}");
            }
        }
    }

    [Fact]
    public void Log_WaitsOnlyOnceForALockedFile()
    {
        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        // A wait for each of the 20 lines takes 10 s, so a slow machine does not look like one.
        var log = new FileLog(_tempDirectory, clock: () => now) { WriteWait = TimeSpan.FromMilliseconds(500) };
        log.Info("app", "before");
        using (new FileStream(log.CurrentLogPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var watch = Stopwatch.StartNew();
            for (var i = 0; i < 20; i++)
            {
                log.Info("app", "locked");
            }

            Assert.True(watch.ElapsedMilliseconds < 8000, $"20 lines took {watch.ElapsedMilliseconds} ms.");
        }

        log.Info("app", "after");

        Assert.Contains("after", File.ReadAllText(log.CurrentLogPath));
    }

    public void Dispose() => TestDirectory.Delete(_tempDirectory);
}
