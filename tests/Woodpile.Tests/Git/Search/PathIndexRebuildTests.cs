using Woodpile.Git.Running;
using Woodpile.Git.Search;
using Woodpile.Platform.Logging;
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

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }
}
