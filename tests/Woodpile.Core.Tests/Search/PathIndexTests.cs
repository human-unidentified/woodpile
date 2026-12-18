using System.Text;
using Woodpile.Core.Search;
using Woodpile.Core.Tests.Fixtures;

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
        var builder = new PathIndexBuilder(repo.Runner);
        var index = new PathIndex();
        await builder.BuildAsync(repo.RepoPath, index, cachePath);

        Assert.True(index.IsComplete);
        Assert.Equal(3, index.CommitCount);
        Assert.Equal(3, await builder.CountCommitsAsync(repo.RepoPath));
        Assert.Equal([secondSha, firstSha], index.Search("app.cs"));
        Assert.Equal([thirdSha], index.Search("файл"));
        Assert.Equal([firstSha], index.Search("readme"));
        Assert.True(File.Exists(cachePath));

        repo.WriteFile("new-file.txt", "new\n");
        repo.Commit("Fourth");
        var fourthSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var loaded = PathIndexCache.Load(cachePath);
        Assert.NotNull(loaded);
        await builder.BuildAsync(repo.RepoPath, loaded!, cachePath);

        Assert.Equal(4, loaded!.CommitCount);
        Assert.Equal([fourthSha], loaded.Search("new-file"));
        var reloaded = PathIndexCache.Load(cachePath);
        Assert.NotNull(reloaded);
        Assert.True(reloaded!.IsComplete);
        Assert.Equal([fourthSha], reloaded.Search("new-file"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }
}
