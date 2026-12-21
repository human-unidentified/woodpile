using System.Text;
using Woodpile.Core.Tests.Fixtures;
using Woodpile.Git.Running;
using Woodpile.Git.Search;
using Woodpile.Platform.Logging;

namespace Woodpile.Core.Tests.Search;

public sealed class PathIndexTests : IDisposable
{
    private readonly string _tempDirectory;

    public PathIndexTests()
    {
        _tempDirectory = Directory.CreateTempSubdirectory("woodpile-pathindex-").FullName;
    }

    [Fact]
    public void Search_MatchesPathSubstringCaseInsensitively()
    {
        var index = new PathIndex();
        index.AddCommit("1111111111111111111111111111111111111111", ["src/App.cs", "README.md"]);
        index.AddCommit("2222222222222222222222222222222222222222", ["docs/readme.md"]);

        Assert.Equal(
            ["1111111111111111111111111111111111111111"],
            index.Search("app.cs"));
        Assert.Equal(
            ["1111111111111111111111111111111111111111", "2222222222222222222222222222222222222222"],
            index.Search("README"));
        Assert.Equal(3, index.PathCount);
        Assert.Empty(index.Search(string.Empty));
    }

    [Fact]
    public void Cache_RoundTripsAndRejectsInvalidHeader()
    {
        var index = new PathIndex();
        index.AddCommit("1111111111111111111111111111111111111111", ["src/App.cs", "src/Other.cs"]);
        var cachePath = Path.Combine(_tempDirectory, "cache", "paths.bin");

        PathIndexCache.Save(cachePath, index);
        var loaded = PathIndexCache.Load(cachePath);

        Assert.NotNull(loaded);
        Assert.False(loaded!.IsComplete);
        Assert.Equal(1, loaded.CommitCount);
        Assert.Equal(2, loaded.PathCount);
        Assert.Equal(
            ["1111111111111111111111111111111111111111"],
            loaded.Search("other"));

        var corruptPath = Path.Combine(_tempDirectory, "cache", "corrupt.bin");
        using (var stream = File.Create(corruptPath))
        using (var writer = new BinaryWriter(stream, Encoding.UTF8))
        {
            writer.Write(new byte[] { 0x57, 0x50, 0x50, 0x49 });
            writer.Write(999);
        }

        Assert.Null(PathIndexCache.Load(corruptPath));
        Assert.Null(PathIndexCache.Load(Path.Combine(_tempDirectory, "missing.bin")));

        var oldPath = Path.Combine(_tempDirectory, "cache", "old.bin");
        using (var stream = File.Create(oldPath))
        using (var writer = new BinaryWriter(stream, Encoding.UTF8))
        {
            writer.Write(new byte[] { 0x57, 0x50, 0x50, 0x49 });
            writer.Write(1);
            writer.Write(true);
            writer.Write(0);
            writer.Write(0);
        }

        Assert.Null(PathIndexCache.Load(oldPath));
    }

    [Fact]
    public void GetCachePath_IsStableAndPointsToPathsBin()
    {
        var first = PathIndexCache.GetCachePath(Path.Combine(_tempDirectory, "root"), Path.Combine(_tempDirectory, "repo"));
        var second = PathIndexCache.GetCachePath(Path.Combine(_tempDirectory, "root"), Path.Combine(_tempDirectory, "repo"));

        Assert.Equal(first, second);
        Assert.EndsWith(Path.Combine("paths.bin"), first);
    }

    [Fact]
    public async Task BuildAsync_IndexesHistoryAndLoadsIncrementallyFromCache()
    {
        using var repo = new TempRepo();
        repo.WriteFile("src/app.cs", "one\n");
        repo.WriteFile("README.md", "readme\n");
        repo.Commit("First");
        var firstSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("src/app.cs", "two\n");
        repo.Commit("Second");
        var secondSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.WriteFile("dir with space/файл.txt", "text\n");
        repo.Commit("Third");
        var thirdSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        var cachePath = Path.Combine(_tempDirectory, "repo-cache", "paths.bin");
        var log = new MemoryCommandLog();
        var builder = new PathIndexBuilder(new GitRunner(repo.Runner.ExecutablePath, log));
        var index = new PathIndex();
        await builder.BuildAsync(repo.RepoPath, index, cachePath);

        Assert.True(index.IsComplete);
        Assert.Equal(3, index.CommitCount);
        Assert.Equal(3, await builder.CountCommitsAsync(repo.RepoPath));
        Assert.Equal([secondSha, firstSha], index.Search("app.cs"));
        Assert.Equal([thirdSha], index.Search("файл"));
        Assert.Equal([firstSha], index.Search("readme"));
        Assert.True(File.Exists(cachePath));

        var firstEntries = log.Entries.Count;
        repo.WriteFile("new-file.txt", "new\n");
        repo.Commit("Fourth");
        var fourthSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var loaded = PathIndexCache.Load(cachePath);
        Assert.NotNull(loaded);
        await builder.BuildAsync(repo.RepoPath, loaded!, cachePath);

        Assert.Equal(4, loaded!.CommitCount);
        Assert.Equal([fourthSha], loaded.Search("new-file"));
        var incrementalEntries = log.Entries.Skip(firstEntries).ToArray();
        Assert.DoesNotContain(incrementalEntries, entry => IsNameOnlyLog(entry) && entry.Arguments.Contains("--all"));
        Assert.Contains(incrementalEntries, IsNameOnlyLog);
        var reloaded = PathIndexCache.Load(cachePath);
        Assert.NotNull(reloaded);
        Assert.True(reloaded!.IsComplete);
        Assert.Equal([fourthSha], reloaded.Search("new-file"));

        var secondEntries = log.Entries.Count;
        await builder.BuildAsync(repo.RepoPath, reloaded!, cachePath);
        Assert.DoesNotContain(log.Entries.Skip(secondEntries), IsNameOnlyLog);
    }

    [Fact]
    public async Task BuildAsync_AfterAmend_AppendsRewrittenHistoryIncrementally()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("feature.txt", "two\n");
        repo.Commit("Second");
        var oldSecondSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        var cachePath = Path.Combine(_tempDirectory, "repo-cache", "paths.bin");
        var log = new MemoryCommandLog();
        var builder = new PathIndexBuilder(new GitRunner(repo.Runner.ExecutablePath, log));
        var index = new PathIndex();
        await builder.BuildAsync(repo.RepoPath, index, cachePath);
        Assert.Contains(oldSecondSha, index.Search("feature"));

        repo.WriteFile("amended.txt", "three\n");
        repo.Run("add", "-A");
        repo.Run("commit", "--amend", "--quiet", "-m", "Second amended");
        var newSecondSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        Assert.NotEqual(oldSecondSha, newSecondSha);

        var entriesBefore = log.Entries.Count;
        var loaded = PathIndexCache.Load(cachePath);
        Assert.NotNull(loaded);
        await builder.BuildAsync(repo.RepoPath, loaded!, cachePath);

        Assert.Contains(newSecondSha, loaded!.Search("amended"));
        var incrementalEntries = log.Entries.Skip(entriesBefore).ToArray();
        Assert.DoesNotContain(incrementalEntries, entry => IsNameOnlyLog(entry) && entry.Arguments.Contains("--all"));
        Assert.Contains(incrementalEntries, IsNameOnlyLog);

        var reloaded = PathIndexCache.Load(cachePath);
        Assert.NotNull(reloaded);
        Assert.Contains(newSecondSha, reloaded!.Search("amended"));
    }

    [Fact]
    public async Task BuildAsync_AfterMissingOldTip_FallsBackToFullRebuild()
    {
        using var repo = new TempRepo();
        repo.WriteFile("first.txt", "one\n");
        repo.Commit("First");
        var cachePath = Path.Combine(_tempDirectory, "repo-cache", "paths.bin");
        var builder = new PathIndexBuilder(repo.Runner);
        var index = new PathIndex();
        await builder.BuildAsync(repo.RepoPath, index, cachePath);

        var bytes = File.ReadAllBytes(cachePath);
        for (var i = bytes.Length - 20; i < bytes.Length; i++)
        {
            bytes[i] = 0x11;
        }

        File.WriteAllBytes(cachePath, bytes);
        repo.WriteFile("second.txt", "two\n");
        repo.Commit("Second");
        var secondSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var loaded = PathIndexCache.Load(cachePath);
        Assert.NotNull(loaded);
        await builder.BuildAsync(repo.RepoPath, loaded!, cachePath);

        Assert.Contains(secondSha, loaded!.Search("second"));
        var reloaded = PathIndexCache.Load(cachePath);
        Assert.NotNull(reloaded);
        Assert.Contains(secondSha, reloaded!.Search("second"));
    }

    [Fact]
    public async Task Coordinator_SharesIndexPerCommonDir()
    {
        using var repo = new TempRepo();
        repo.WriteFile("first.txt", "one\n");
        repo.Commit("First");
        var commonDir = Path.Combine(repo.RepoPath, ".git");
        var cachePath = Path.Combine(_tempDirectory, "repo-cache", "paths.bin");
        var coordinator = new PathIndexBuildCoordinator();

        var first = coordinator.GetOrLoad(commonDir, cachePath);
        var second = coordinator.GetOrLoad(commonDir + Path.DirectorySeparatorChar, cachePath);
        Assert.Same(first, second);
        await coordinator.BuildAsync(commonDir, repo.Runner, repo.RepoPath, cachePath);
        Assert.True(first.IsComplete);

        repo.WriteFile("second.txt", "two\n");
        repo.Commit("Second");
        var secondSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        await coordinator.BuildAsync(commonDir, repo.Runner, repo.RepoPath, cachePath);
        Assert.Contains(secondSha, first.Search("second"));
    }

    private static bool IsNameOnlyLog(CommandLogEntry entry) =>
        entry.Arguments.Contains("log") && entry.Arguments.Contains("--name-only");

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }
}
