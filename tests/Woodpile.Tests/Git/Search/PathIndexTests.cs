using System.Text;
using Woodpile.Git.Search;

using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Search;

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
            index.Search("app.cs", cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(
            ["1111111111111111111111111111111111111111", "2222222222222222222222222222222222222222"],
            index.Search("README", cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(3, index.PathCount);
        Assert.Empty(index.Search(string.Empty, cancellationToken: TestContext.Current.CancellationToken));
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
            loaded.Search("other", cancellationToken: TestContext.Current.CancellationToken));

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

    public void Dispose() => TestDirectory.Delete(_tempDirectory);
}
