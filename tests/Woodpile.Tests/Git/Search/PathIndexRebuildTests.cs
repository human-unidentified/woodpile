using System.Diagnostics;
using Woodpile.Git.Search;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Search;

[Trait("Category", "Integration")]
public sealed class PathIndexRebuildTests : IDisposable
{
    private readonly string _tempDirectory;

    public PathIndexRebuildTests()
    {
        _tempDirectory = Directory.CreateTempSubdirectory("woodpile-pathindex-").FullName;
    }

    [Fact]
    public async Task BuildAsync_AfterMissingOldTip_FallsBackToFullRebuild()
    {
        using var repo = new TempRepo();
        repo.WriteFile("first.txt", "one\n");
        repo.Commit("First");
        var cachePath = Path.Combine(_tempDirectory, "repo-cache", "paths.bin");
        var builder = new PathIndexBuilder(repo.Runner, ProcessPriorityClass.Normal);
        var index = new PathIndex();
        await builder.BuildAsync(repo.RepoPath, index, cachePath, cancellationToken: TestContext.Current.CancellationToken);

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
        await builder.BuildAsync(repo.RepoPath, loaded!, cachePath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains(secondSha, loaded!.Search("second", cancellationToken: TestContext.Current.CancellationToken));
        var reloaded = PathIndexCache.Load(cachePath);
        Assert.NotNull(reloaded);
        Assert.Contains(secondSha, reloaded!.Search("second", cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Coordinator_SharesIndexPerCommonDir()
    {
        using var repo = new TempRepo();
        repo.WriteFile("first.txt", "one\n");
        repo.Commit("First");
        var commonDir = Path.Combine(repo.RepoPath, ".git");
        var cachePath = Path.Combine(_tempDirectory, "repo-cache", "paths.bin");
        var coordinator = new PathIndexBuildCoordinator(priorityClass: ProcessPriorityClass.Normal);

        var first = coordinator.GetOrLoad(commonDir, cachePath, TestContext.Current.CancellationToken);
        var second = coordinator.GetOrLoad(commonDir + Path.DirectorySeparatorChar, cachePath, TestContext.Current.CancellationToken);
        Assert.Same(first, second);
        await coordinator.BuildAsync(commonDir, repo.Runner, repo.RepoPath, cachePath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(first.IsComplete);

        repo.WriteFile("second.txt", "two\n");
        repo.Commit("Second");
        var secondSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        await coordinator.BuildAsync(commonDir, repo.Runner, repo.RepoPath, cachePath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(secondSha, first.Search("second", cancellationToken: TestContext.Current.CancellationToken));
    }

    public void Dispose() => TestDirectory.Delete(_tempDirectory);
}
