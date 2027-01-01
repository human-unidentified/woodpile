using System.Diagnostics;
using Woodpile.Git.Running;
using Woodpile.Git.Search;
using Woodpile.Platform.Logging;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Search;

[Trait("Category", "Integration")]
public sealed class PathIndexGitTests : IDisposable
{
    private readonly string _tempDirectory;

    public PathIndexGitTests()
    {
        _tempDirectory = Directory.CreateTempSubdirectory("woodpile-pathindex-").FullName;
    }

    [Fact]
    public async Task BuildAsync_RenamedFile_IsFoundByTheOldName()
    {
        using var repo = new TempRepo();
        repo.WriteFile("old-name.txt", "text\n");
        repo.Commit("Add");
        repo.Run("mv", "old-name.txt", "new-name.txt");
        repo.Commit("Rename");
        var renameSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var index = new PathIndex();

        await new PathIndexBuilder(repo.Runner, ProcessPriorityClass.Normal).BuildAsync(repo.RepoPath, index, Path.Combine(_tempDirectory, "paths.bin"), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(renameSha, index.Search("old-name", TestContext.Current.CancellationToken)[0]);
        Assert.Equal([renameSha], index.Search("new-name", cancellationToken: TestContext.Current.CancellationToken));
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
        var builder = new PathIndexBuilder(new GitRunner(repo.Runner.ExecutablePath, log), ProcessPriorityClass.Normal);
        var index = new PathIndex();
        await builder.BuildAsync(repo.RepoPath, index, cachePath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(index.IsComplete);
        Assert.Equal(3, index.CommitCount);
        Assert.Equal(3, await builder.CountCommitsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        Assert.Equal([secondSha, firstSha], index.Search("app.cs", cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([thirdSha], index.Search("файл", cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([firstSha], index.Search("readme", cancellationToken: TestContext.Current.CancellationToken));
        Assert.True(File.Exists(cachePath));

        var firstEntries = log.Entries.Count;
        repo.WriteFile("new-file.txt", "new\n");
        repo.Commit("Fourth");
        var fourthSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var loaded = PathIndexCache.Load(cachePath);
        Assert.NotNull(loaded);
        await builder.BuildAsync(repo.RepoPath, loaded!, cachePath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(4, loaded!.CommitCount);
        Assert.Equal([fourthSha], loaded.Search("new-file", cancellationToken: TestContext.Current.CancellationToken));
        var incrementalEntries = log.Entries.Skip(firstEntries).ToArray();
        Assert.DoesNotContain(incrementalEntries, entry => IsNameOnlyLog(entry) && entry.Arguments.Contains("--all"));
        Assert.Contains(incrementalEntries, IsNameOnlyLog);
        var reloaded = PathIndexCache.Load(cachePath);
        Assert.NotNull(reloaded);
        Assert.True(reloaded!.IsComplete);
        Assert.Equal([fourthSha], reloaded.Search("new-file", cancellationToken: TestContext.Current.CancellationToken));

        var secondEntries = log.Entries.Count;
        await builder.BuildAsync(repo.RepoPath, reloaded!, cachePath, cancellationToken: TestContext.Current.CancellationToken);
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
        var builder = new PathIndexBuilder(new GitRunner(repo.Runner.ExecutablePath, log), ProcessPriorityClass.Normal);
        var index = new PathIndex();
        await builder.BuildAsync(repo.RepoPath, index, cachePath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(oldSecondSha, index.Search("feature", cancellationToken: TestContext.Current.CancellationToken));

        repo.WriteFile("amended.txt", "three\n");
        repo.Run("add", "-A");
        repo.Run("commit", "--amend", "--quiet", "-m", "Second amended");
        var newSecondSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        Assert.NotEqual(oldSecondSha, newSecondSha);

        var entriesBefore = log.Entries.Count;
        var loaded = PathIndexCache.Load(cachePath);
        Assert.NotNull(loaded);
        await builder.BuildAsync(repo.RepoPath, loaded!, cachePath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains(newSecondSha, loaded!.Search("amended", cancellationToken: TestContext.Current.CancellationToken));
        var incrementalEntries = log.Entries.Skip(entriesBefore).ToArray();
        Assert.DoesNotContain(incrementalEntries, entry => IsNameOnlyLog(entry) && entry.Arguments.Contains("--all"));
        Assert.Contains(incrementalEntries, IsNameOnlyLog);

        var reloaded = PathIndexCache.Load(cachePath);
        Assert.NotNull(reloaded);
        Assert.Contains(newSecondSha, reloaded!.Search("amended", cancellationToken: TestContext.Current.CancellationToken));
    }

    private static bool IsNameOnlyLog(CommandLogEntry entry) =>
        entry.Arguments.Contains("log") && entry.Arguments.Contains("--name-only");

    public void Dispose() => TestDirectory.Delete(_tempDirectory);
}
