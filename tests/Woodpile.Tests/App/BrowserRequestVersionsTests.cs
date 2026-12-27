using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class BrowserRequestVersionsTests
{
    [Fact]
    public void TryAccept_RejectsAnOlderRequestForTheSameReference()
    {
        var versions = new BrowserRequestVersions();
        var older = versions.Reserve();
        var newer = versions.Reserve();
        Assert.True(versions.TryAccept("/repo", "refs/heads/main", older));
        Assert.True(versions.TryAccept("/repo", "refs/heads/main", newer));

        Assert.False(versions.TryAccept("/repo", "refs/heads/main", older));
        Assert.True(versions.TryAccept("/repo", "refs/heads/side", older));
    }

    [Fact]
    public void CanReroute_RejectsAStaleRequestForTheSameReference()
    {
        var versions = new BrowserRequestVersions();
        var first = versions.Reserve();
        Assert.True(versions.TryAccept("/repo", "refs/heads/main", first));
        var second = versions.Reserve();
        Assert.True(versions.TryAccept("/repo", "refs/heads/main", second));

        Assert.False(versions.CanReroute("/repo", "refs/heads/main", first, sourceWindowOpen: true, tabClosed: false));
        Assert.True(versions.CanReroute("/repo", "refs/heads/main", second, sourceWindowOpen: true, tabClosed: false));
        Assert.True(versions.CanReroute("/repo", "refs/heads/side", first, sourceWindowOpen: true, tabClosed: false));
    }

    [Fact]
    public void CanReroute_RejectsClosedSourceWindowOrClosedTab()
    {
        var versions = new BrowserRequestVersions();
        var version = versions.Reserve();
        Assert.True(versions.TryAccept("/repo", "refs/heads/main", version));

        Assert.False(versions.CanReroute("/repo", "refs/heads/main", version, sourceWindowOpen: false, tabClosed: false));
        Assert.False(versions.CanReroute("/repo", "refs/heads/main", version, sourceWindowOpen: true, tabClosed: true));
        Assert.True(versions.CanReroute("/repo", "refs/heads/main", version, sourceWindowOpen: true, tabClosed: false));
    }
}
