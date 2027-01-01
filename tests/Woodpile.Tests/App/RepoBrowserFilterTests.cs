using System.Runtime.CompilerServices;
using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class RepoBrowserFilterTests
{
    [Fact]
    public void Match_NoMatch_ReturnsNoRows()
    {
        var result = RepoFileFilter.Match(["src/a.cs", "docs/b.md"], "missing", TestContext.Current.CancellationToken);

        Assert.Empty(result.Matches);
        Assert.Equal(0, result.TotalMatches);
        Assert.False(result.Truncated);
    }

    [Fact]
    public void Match_OneMatch_ReturnsItsFullPath()
    {
        var result = RepoFileFilter.Match(["src/a.cs", "docs/b.md"], "B.MD", TestContext.Current.CancellationToken);

        var match = Assert.Single(result.Matches);
        Assert.Equal("docs/b.md", match.Path);
        Assert.Equal("docs/b.md", match.DisplayPath);
        Assert.Equal(1, result.TotalMatches);
        Assert.False(result.Truncated);
    }

    [Fact]
    public void Match_SubstringIsCaseInsensitiveOnTheWholePath()
    {
        var paths = new[] { "src/App/Program.cs", "docs/readme.md", "src/app/appsettings.json" };

        var byName = RepoFileFilter.Match(paths, "PROGRAM", TestContext.Current.CancellationToken);
        var byFolder = RepoFileFilter.Match(paths, "SRC/APP", TestContext.Current.CancellationToken);
        var byMiddle = RepoFileFilter.Match(paths, "pp/app", TestContext.Current.CancellationToken);

        Assert.Equal(["src/App/Program.cs"], byName.Matches.Select(match => match.Path));
        Assert.Equal(["src/App/Program.cs", "src/app/appsettings.json"], byFolder.Matches.Select(match => match.Path));
        Assert.Equal(["src/app/appsettings.json"], byMiddle.Matches.Select(match => match.Path));
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 1, false)]
    [InlineData(500, 500, false)]
    [InlineData(501, 500, true)]
    public void Match_CapsAt500AndReportsMoreMatches(int matching, int shown, bool truncated)
    {
        var paths = Enumerable.Range(0, matching).Select(index => $"dir/match-{index:D4}.txt").ToArray();

        var result = RepoFileFilter.Match(paths, "match-", TestContext.Current.CancellationToken);

        Assert.Equal(shown, result.Matches.Count);
        Assert.Equal(matching, result.TotalMatches);
        Assert.Equal(truncated, result.Truncated);
        if (matching > 500)
        {
            Assert.DoesNotContain(result.Matches, match => match.Path == "dir/match-0500.txt");
        }
    }

    [Fact]
    public void Match_PreservesInputOrderAcrossCalls()
    {
        var paths = new[] { "z/a.cs", "A/a.cs", "b/a.cs", "a/A.cs" };

        var first = RepoFileFilter.Match(paths, "a.cs", TestContext.Current.CancellationToken);
        var second = RepoFileFilter.Match(paths, "a.cs", TestContext.Current.CancellationToken);

        Assert.Equal(paths, first.Matches.Select(match => match.Path));
        Assert.Equal(first.Matches.Select(match => match.Path), second.Matches.Select(match => match.Path));
    }

    [Fact]
    public void Match_CyrillicSpacesAndControlCharacters_KeepSourcePathAndEscapeDisplay()
    {
        var paths = new[]
        {
            "папка/ф файл.txt",
            "tab\tфайл.txt",
            "line\nфайл.txt",
            "cr\rфайл.txt",
            "ctl\u0001файл.txt",
        };

        var result = RepoFileFilter.Match(paths, "ФАЙЛ", TestContext.Current.CancellationToken);

        Assert.Equal(paths, result.Matches.Select(match => match.Path));
        Assert.Equal("папка/ф файл.txt", result.Matches[0].DisplayPath);
        Assert.Equal("tab\\tфайл.txt", result.Matches[1].DisplayPath);
        Assert.Equal("line\\nфайл.txt", result.Matches[2].DisplayPath);
        Assert.Equal("cr\\rфайл.txt", result.Matches[3].DisplayPath);
        Assert.Equal("ctl\\u0001файл.txt", result.Matches[4].DisplayPath);
        Assert.All(result.Matches, match =>
        {
            Assert.Equal(match.DisplayPath, match.PathToolTip);
            Assert.Equal(match.DisplayPath, match.ToString());
            Assert.DoesNotContain(match.DisplayPath, character => character < ' ');
        });
        Assert.Equal(["папка/ф файл.txt"], RepoFileFilter.Match(paths, "ф файл", TestContext.Current.CancellationToken).Matches.Select(match => match.Path));
        Assert.Equal(["tab\tфайл.txt"], RepoFileFilter.Match(paths, "\t", TestContext.Current.CancellationToken).Matches.Select(match => match.Path));
        Assert.Equal(["line\nфайл.txt"], RepoFileFilter.Match(paths, "\n", TestContext.Current.CancellationToken).Matches.Select(match => match.Path));
    }

    [Fact]
    public void Match_SameNameInDifferentFolders_ShowsBothFullPaths()
    {
        var result = RepoFileFilter.Match(["docs/readme.md", "src/readme.md"], "readme", TestContext.Current.CancellationToken);

        Assert.Equal(["docs/readme.md", "src/readme.md"], result.Matches.Select(match => match.Path));
        Assert.Equal(["docs/readme.md", "src/readme.md"], result.Matches.Select(match => match.DisplayPath));
    }

    [Fact]
    public void Match_EscapesBackslashesControlsAndFormattingWithoutChangingPaths()
    {
        var paths = new[] { "tab\t.txt", "tab\\t.txt", "c1\u0085.txt", "bidi\u202E.txt" };
        var matches = RepoFileFilter.Match(paths, ".txt", TestContext.Current.CancellationToken).Matches;

        Assert.Equal(paths, matches.Select(match => match.Path));
        Assert.Equal(["tab\\t.txt", "tab\\\\t.txt", "c1\\u0085.txt", "bidi\\u202E.txt"],
            matches.Select(match => match.DisplayPath));
        Assert.Equal(matches.Select(match => match.DisplayPath), matches.Select(match => match.PathToolTip));
    }

    [Fact]
    public void Match_CancelledToken_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(
            () => RepoFileFilter.Match(["a.txt"], "a", cancellation.Token));
    }

    [Fact]
    public async Task PathListCache_ReusesCompletedListByTreeOid()
    {
        var cache = new RepoTreeCache();
        var calls = 0;
        var firstPaths = (IReadOnlyList<string>)["b.txt", "a.txt"];
        Task<IReadOnlyList<string>> Load(CancellationToken _)
        {
            calls++;
            return Task.FromResult(firstPaths);
        }

        var first = await cache.GetPathListAsync("tree-1", Load, TestContext.Current.CancellationToken);
        var second = await cache.GetPathListAsync("tree-1", Load, TestContext.Current.CancellationToken);

        Assert.Same(firstPaths, first);
        Assert.Same(first, second);
        Assert.Equal(1, calls);
        Assert.Equal(1, cache.PathListCount);
        Assert.True(cache.TryGetPathList("tree-1", out var cached));
        Assert.Same(firstPaths, cached);
    }

    [Fact]
    public async Task PathListCache_SingleFlightSharesOneLoad()
    {
        var cache = new RepoTreeCache();
        var calls = 0;
        var gate = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var paths = (IReadOnlyList<string>)["src/a.cs"];
        Task<IReadOnlyList<string>> Load(CancellationToken _)
        {
            Interlocked.Increment(ref calls);
            return gate.Task;
        }

        var first = cache.GetPathListAsync("tree", Load, TestContext.Current.CancellationToken);
        var second = cache.GetPathListAsync("tree", Load, TestContext.Current.CancellationToken);
        Assert.Equal(1, calls);
        gate.SetResult(paths);

        Assert.Same(paths, await first.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Same(paths, await second.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal(1, calls);
        Assert.Equal(1, cache.PathListCount);
    }

    [Fact]
    public async Task PathListCache_FailedLoad_IsNotCached()
    {
        var cache = new RepoTreeCache();
        var calls = 0;
        var paths = (IReadOnlyList<string>)["src/a.cs"];
        Task<IReadOnlyList<string>> Load(CancellationToken _)
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                return Task.FromException<IReadOnlyList<string>>(new IOException("stream broke"));
            }

            return Task.FromResult(paths);
        }

        await Assert.ThrowsAsync<IOException>(() => cache.GetPathListAsync("tree", Load, TestContext.Current.CancellationToken));
        Assert.Equal(0, cache.PathListCount);
        Assert.False(cache.TryGetPathList("tree", out _));

        var result = await cache.GetPathListAsync("tree", Load, TestContext.Current.CancellationToken);
        Assert.Same(paths, result);
        Assert.Equal(2, calls);
        Assert.Equal(1, cache.PathListCount);
    }

    [Fact]
    public async Task PathListCache_KeepsLimitedEntriesAndClearDropsThem()
    {
        var cache = new RepoTreeCache(capacity: 2, pathListCapacity: 2);
        var one = (IReadOnlyList<string>)["one"];
        var two = (IReadOnlyList<string>)["two"];
        var three = (IReadOnlyList<string>)["three"];
        cache.SetPathList("t1", one);
        cache.SetPathList("t2", two);
        Assert.True(cache.TryGetPathList("t1", out _));

        cache.SetPathList("t3", three);

        Assert.True(cache.TryGetPathList("t1", out var kept));
        Assert.Same(one, kept);
        Assert.False(cache.TryGetPathList("t2", out _));
        Assert.True(cache.TryGetPathList("t3", out _));
        Assert.Equal(2, cache.PathListCount);

        cache.Set("tree-oid", []);
        cache.Clear();
        Assert.Equal(0, cache.PathListCount);
        Assert.Equal(0, cache.Count);
        Assert.False(cache.TryGetPathList("t1", out _));
        Assert.False(cache.TryGetPathList("t3", out _));
    }

    [Fact]
    public async Task PathListCache_CancellingLastWaiter_CancelsSharedLoadAndDoesNotCache()
    {
        var cache = new RepoTreeCache();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loadToken = CancellationToken.None;
        async Task<IReadOnlyList<string>> Load(CancellationToken token)
        {
            loadToken = token;
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return ["late.cs"];
        }

        using var cancellation = new CancellationTokenSource();
        var load = cache.GetPathListAsync("tree", Load, cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.True(loadToken.IsCancellationRequested);
        Assert.Equal(0, cache.PathListCount);
        Assert.False(cache.TryGetPathList("tree", out _));
    }

    [Fact]
    public async Task PathListCache_CancellingOneWaiter_KeepsSharedLoadForTheOther()
    {
        var cache = new RepoTreeCache();
        var gate = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loadToken = CancellationToken.None;
        async Task<IReadOnlyList<string>> Load(CancellationToken token)
        {
            loadToken = token;
            started.TrySetResult();
            return await gate.Task.WaitAsync(token);
        }

        using var firstCancellation = new CancellationTokenSource();
        var first = cache.GetPathListAsync("tree", Load, firstCancellation.Token);
        var second = cache.GetPathListAsync("tree", Load, TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        firstCancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.False(loadToken.IsCancellationRequested);

        var paths = (IReadOnlyList<string>)["kept.cs"];
        gate.SetResult(paths);

        Assert.Same(paths, await second.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal(1, cache.PathListCount);
    }

    [Fact]
    public async Task PathListCache_ClearCancelsInFlightLoadAndLateResultIsNotCached()
    {
        var cache = new RepoTreeCache();
        var gate = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loadToken = CancellationToken.None;
        async Task<IReadOnlyList<string>> Load(CancellationToken token)
        {
            loadToken = token;
            started.TrySetResult();
            return await gate.Task;
        }

        var load = cache.GetPathListAsync("tree", Load, TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        cache.Clear();
        Assert.True(loadToken.IsCancellationRequested);

        gate.SetResult(["late.cs"]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal(0, cache.PathListCount);
        Assert.False(cache.TryGetPathList("tree", out _));
    }

    [Fact]
    public void PathListCache_ClearReleasesStoredLists()
    {
        var weak = CacheAndRelease();

        for (var attempt = 0; attempt < 3; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(weak.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CacheAndRelease()
    {
        var cache = new RepoTreeCache();
        var paths = Enumerable.Range(0, 1000).Select(index => $"folder/file-{index:D4}.txt").ToArray();
        cache.SetPathList("tree", paths);
        var weak = new WeakReference(paths);
        cache.Clear();
        return weak;
    }
}
