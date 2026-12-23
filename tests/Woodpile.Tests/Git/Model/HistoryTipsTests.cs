using Woodpile.Git.Model;

namespace Woodpile.Tests.Git.Model;

public sealed class HistoryTipsTests
{
    private static readonly RefInfo Main = new("main", RefKind.LocalBranch, "a1", "origin/main", IsCurrent: true, UpstreamRef: "refs/remotes/origin/main");
    private static readonly RefInfo Upstream = new("origin/main", RefKind.RemoteBranch, "b1");
    private static readonly RefInfo Other = new("origin/other", RefKind.RemoteBranch, "c1");
    private static readonly RefInfo[] Loaded = [Main, Upstream, Other];

    [Fact]
    public void CurrentBranch_IgnoresOtherRefs()
    {
        Assert.False(NeedsReload(false, [Main, Upstream, Other with { TargetSha = "c2" }]));
        Assert.False(NeedsReload(false, [Main, Upstream]));
        Assert.False(NeedsReload(false, [.. Loaded, new("v1", RefKind.Tag, "d1")]));
    }

    [Fact]
    public void CurrentBranch_ReloadsForANewHeadOrUpstream()
    {
        Assert.True(NeedsReload(false, [Main with { TargetSha = "a2" }, Upstream, Other]));
        Assert.True(NeedsReload(false, [Main, Upstream with { TargetSha = "b2" }, Other]));
        Assert.True(NeedsReload(false, [Main with { Upstream = "origin/other", UpstreamRef = "refs/remotes/origin/other" }, Upstream, Other]));
        Assert.True(NeedsReload(false, [Main with { Upstream = null, UpstreamRef = null }, Upstream, Other]));
        Assert.True(NeedsReload(false, [Main, Other]));
    }

    [Fact]
    public void BranchAtTheSameCommits_NeedsNoReload()
    {
        RefInfo[] switched = [Main with { IsCurrent = false }, Main with { Name = "copy" }, Upstream, Other];

        Assert.False(NeedsReload(false, switched));
        Assert.False(NeedsReload(true, switched));
    }

    [Fact]
    public void LocalUpstream_IsFound()
    {
        RefInfo[] loaded = [Main with { Upstream = "base", UpstreamRef = "refs/heads/base" }, new("base", RefKind.LocalBranch, "e1")];

        Assert.True(HistoryTips.NeedsReload(Tips(false, loaded), Tips(false, [loaded[0], loaded[1] with { TargetSha = "e2" }])));
    }

    [Fact]
    public void DeletedUpstream_ReloadsOnlyWhenItReturns()
    {
        Assert.False(HistoryTips.NeedsReload(Tips(false, [Main]), Tips(false, [Main, Other])));
        Assert.True(HistoryTips.NeedsReload(Tips(false, [Main]), Tips(false, Loaded)));
    }

    [Fact]
    public void AllBranches_ReloadsForAnyNewOrMissingTip()
    {
        Assert.True(NeedsReload(true, [Main, Upstream, Other with { TargetSha = "c2" }]));
        Assert.True(NeedsReload(true, [Main, Upstream]));
        Assert.True(NeedsReload(true, [.. Loaded, new("v1", RefKind.Tag, "d1")]));
    }

    [Fact]
    public void AllBranches_KeepsTheRowsWhenOnlyNamesChange()
    {
        Assert.False(NeedsReload(true, [Main, Upstream, Other with { Name = "origin/renamed" }]));
        Assert.False(NeedsReload(true, [.. Loaded, new("v1", RefKind.Tag, "c1")]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetachedHead_ReloadsForANewCommit(bool allBranches)
    {
        RefInfo[] refs = [Main with { IsCurrent = false }, Upstream];
        var loaded = HistoryTips.Create(allBranches, refs, "f1", string.Empty);

        Assert.False(HistoryTips.NeedsReload(loaded, HistoryTips.Create(allBranches, [.. refs, Other with { TargetSha = "b1" }], "f1", string.Empty)));
        Assert.True(HistoryTips.NeedsReload(loaded, HistoryTips.Create(allBranches, refs, "f2", string.Empty)));
    }

    [Fact]
    public void OtherScopeOrShallowBoundary_Reloads()
    {
        RefInfo[] refs = [Main with { Upstream = null, UpstreamRef = null }];

        Assert.True(HistoryTips.NeedsReload(Tips(false, refs), Tips(true, refs)));
        Assert.True(HistoryTips.NeedsReload(Tips(false, refs), HistoryTips.Create(false, refs, "a1", "shallow")));
    }

    [Fact]
    public void UnknownTips_Reload()
    {
        var unknownHead = HistoryTips.Create(false, Loaded, null, string.Empty);

        Assert.True(HistoryTips.NeedsReload(null, Tips(false, Loaded)));
        Assert.True(HistoryTips.NeedsReload(unknownHead, unknownHead));
    }

    private static bool NeedsReload(bool allBranches, RefInfo[] refs) =>
        HistoryTips.NeedsReload(Tips(allBranches, Loaded), Tips(allBranches, refs));

    private static HistoryTips? Tips(bool allBranches, RefInfo[] refs) =>
        HistoryTips.Create(allBranches, refs, refs.First(reference => reference.IsCurrent).TargetSha, string.Empty);
}
