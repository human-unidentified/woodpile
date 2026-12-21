using Woodpile.App.ViewModels;

namespace Woodpile.Core.Tests.App;

public sealed class BlameCacheTests
{
    private static BlameCacheKey Key(string sha, bool whitespace = false) => new(sha, "f.txt", whitespace, false, true);

    private static BlameResult Result(params string[] lines) => new(lines, []);

    [Fact]
    public void TryGet_AfterAdd_ReturnsResult()
    {
        var cache = new BlameCache();
        var result = Result("one");
        cache.Add(Key("a"), result);

        Assert.True(cache.TryGet(Key("a"), out var found));
        Assert.Same(result, found);
    }

    [Fact]
    public void TryGet_OtherOptions_Misses()
    {
        var cache = new BlameCache();
        cache.Add(Key("a"), Result("one"));

        Assert.False(cache.TryGet(Key("a", whitespace: true), out _));
    }

    [Fact]
    public void Add_OverCapacity_DropsLeastRecentlyUsed()
    {
        var cache = new BlameCache();
        for (var i = 0; i < BlameCache.Capacity; i++)
        {
            cache.Add(Key($"sha{i}"), Result());
        }

        Assert.True(cache.TryGet(Key("sha0"), out _));
        cache.Add(Key("extra"), Result());

        Assert.Equal(BlameCache.Capacity, cache.Count);
        Assert.True(cache.TryGet(Key("sha0"), out _));
        Assert.False(cache.TryGet(Key("sha1"), out _));
    }

    [Fact]
    public void Add_SameKey_ReplacesResult()
    {
        var cache = new BlameCache();
        cache.Add(Key("a"), Result("old"));
        var replacement = Result("new");
        cache.Add(Key("a"), replacement);

        Assert.Equal(1, cache.Count);
        Assert.True(cache.TryGet(Key("a"), out var found));
        Assert.Same(replacement, found);
    }
}
