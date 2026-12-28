using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class BrowserWindowRegistryTests
{
    [Fact]
    public void Add_TwoWindowsOfOneRepository_ShareTheCacheAndGetCascadeIndexes()
    {
        var registry = new BrowserWindowRegistry<object>();
        var caches = new List<RepoTreeCache>();
        var indexes = new List<int>();

        registry.Add("/repo", "main", (cache, index) => { caches.Add(cache); indexes.Add(index); return new object(); });
        registry.Add("/repo", "dev", (cache, index) => { caches.Add(cache); indexes.Add(index); return new object(); });

        Assert.Same(caches[0], caches[1]);
        Assert.Equal([0, 1], indexes);
        Assert.Equal(2, registry.Count);
        Assert.Equal(1, registry.CacheCount);
    }

    [Fact]
    public void Remove_LastWindowOfARepository_ClearsAndDropsItsCache()
    {
        var registry = new BrowserWindowRegistry<object>();
        RepoTreeCache? cache = null;
        registry.Add("/repo", "main", (c, _) => { cache = c; return new object(); });
        registry.Add("/repo", "dev", (_, _) => new object());
        cache!.Set("oid", [new TreeEntry("100644", TreeEntryKind.Blob, "x", 1, "a")]);

        registry.Remove("/repo", "main");
        Assert.Equal(1, cache.Count);
        Assert.Equal(1, registry.CacheCount);

        registry.Remove("/repo", "dev");
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, registry.CacheCount);
        Assert.Equal(0, registry.Count);
    }

    [Fact]
    public void Remove_LastWindowOfARepository_ClearsPathListCache()
    {
        var registry = new BrowserWindowRegistry<object>();
        RepoTreeCache? cache = null;
        registry.Add("/repo", "main", (c, _) =>
        {
            cache = c;
            return new object();
        });
        registry.Add("/repo", "dev", (_, _) => new object());
        cache!.SetPathList("tree-oid", ["src/a.cs"]);

        registry.Remove("/repo", "main");
        Assert.Equal(1, cache.PathListCount);

        registry.Remove("/repo", "dev");
        Assert.Equal(0, cache.PathListCount);
        Assert.False(cache.TryGetPathList("tree-oid", out _));
        Assert.Equal(0, registry.CacheCount);
    }

    [Fact]
    public void Remove_SameWindowTwice_ReleasesTheCacheOnce()
    {
        var registry = new BrowserWindowRegistry<object>();
        registry.Add("/repo", "main", (_, _) => new object());
        registry.Add("/repo", "dev", (_, _) => new object());

        registry.Remove("/repo", "main");
        registry.Remove("/repo", "main");

        Assert.Equal(1, registry.CacheCount);
        Assert.Equal(1, registry.Count);
    }

    [Fact]
    public void TryGet_FindsTheWindowOfTheSameRepositoryAndRef()
    {
        var registry = new BrowserWindowRegistry<object>();
        var window = registry.Add("/repo", "main", (_, _) => new object());

        Assert.True(registry.TryGet("/repo", "main", out var found));
        Assert.Same(window, found);
        Assert.False(registry.TryGet("/repo", "dev", out _));
        Assert.False(registry.TryGet("/other", "main", out _));
    }

    [Fact]
    public void Add_ExistingKey_Throws_AndKeepsTheCacheUsersCorrect()
    {
        var registry = new BrowserWindowRegistry<object>();
        registry.Add("/repo", "main", (_, _) => new object());

        Assert.Throws<InvalidOperationException>(() => registry.Add("/repo", "main", (_, _) => new object()));
        registry.Remove("/repo", "main");

        Assert.Equal(0, registry.CacheCount);
        Assert.Equal(0, registry.Count);
    }

    [Fact]
    public void Add_FactoryThrows_DoesNotKeepTheCache()
    {
        var registry = new BrowserWindowRegistry<object>();

        Assert.Throws<InvalidOperationException>(
            () => registry.Add("/repo", "main", (_, _) => throw new InvalidOperationException()));

        Assert.Equal(0, registry.CacheCount);
        Assert.Equal(0, registry.Count);
    }

    [Fact]
    public void Refs_AreCaseSensitiveAndDifferentKindsRemainDistinct()
    {
        var registry = new BrowserWindowRegistry<object>();
        var upper = registry.Add("/repo", "refs/heads/Feature", (_, _) => new object());
        var lower = registry.Add("/repo", "refs/heads/feature", (_, _) => new object());
        var tag = registry.Add("/repo", "refs/tags/Feature", (_, _) => new object());

        Assert.True(registry.TryGet("/repo", "refs/heads/Feature", out var found));
        Assert.Same(upper, found);
        Assert.NotSame(upper, lower);
        Assert.NotSame(upper, tag);
        Assert.Equal(3, registry.Count);
    }

    [Fact]
    public void Rekey_HandlesCollisionAndRemovalByWindowWithoutChangingCacheUsers()
    {
        var registry = new BrowserWindowRegistry<object>();
        RepoTreeCache? cache = null;
        var first = registry.Add("/repo", "a", (c, _) => { cache = c; return new object(); });
        var second = registry.Add("/repo", "b", (_, _) => new object());
        cache!.Set("oid", [new TreeEntry("100644", TreeEntryKind.Blob, "x", 1, "a")]);

        Assert.False(registry.TryRekey(first, "b", out var existing));
        Assert.Same(second, existing);
        Assert.True(registry.TryGet("/repo", "a", out _));
        Assert.True(registry.TryRekey(first, "c", out existing));
        Assert.Null(existing);
        Assert.False(registry.TryGet("/repo", "a", out _));
        Assert.True(registry.TryGet("/repo", "c", out var moved));
        Assert.Same(first, moved);

        registry.Remove(first);
        registry.Remove(first);
        Assert.Equal(1, cache.Count);
        registry.Remove(second);
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, registry.CacheCount);
    }

    [Fact]
    public void Add_ReentrantFactoryCannotOccupyPendingKey()
    {
        var registry = new BrowserWindowRegistry<object>();
        var window = registry.Add("/repo", "main", (_, _) =>
        {
            Assert.Throws<InvalidOperationException>(
                () => registry.Add("/repo", "main", (_, _) => new object()));
            return new object();
        });

        registry.Remove(window);
        Assert.Equal(0, registry.Count);
        Assert.Equal(0, registry.CacheCount);
    }

    [Fact]
    public void RepositoryPath_IsNormalizedButDifferentWorktreesRemainDistinct()
    {
        var registry = new BrowserWindowRegistry<object>();
        var repo = Path.GetFullPath("repo");
        var window = registry.Add(repo, "main", (_, _) => new object());
        registry.Add(Path.Combine(repo, "other"), "main", (_, _) => new object());

        Assert.True(registry.TryGet(Path.Combine(repo, "."), "main", out var found));
        Assert.Same(window, found);
        Assert.Equal(2, registry.CacheCount);
    }
}
