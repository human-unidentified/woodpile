using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class DeletedUpstreamTests
{
    private static readonly RefInfo Topic = new("topic", RefKind.LocalBranch, "a1", "origin/topic", UpstreamRef: "refs/remotes/origin/topic", UpstreamRemoteRef: "refs/heads/topic");
    private static readonly RefInfo Main = new("origin/main", RefKind.RemoteBranch, "a1");
    private static readonly RefInfo Remote = new("origin/topic", RefKind.RemoteBranch, "a1");

    [Fact]
    public void MissingUpstream_IsDeleted()
    {
        Assert.True(DeletedUpstream.Is([Topic, Main], "topic", "origin/topic"));
        Assert.False(DeletedUpstream.Is([Topic, Main, Remote], "topic", "origin/topic"));
    }

    [Fact]
    public void LocalUpstream_IsDeletedWithItsBranch()
    {
        var topic = Topic with { Upstream = "base", UpstreamRef = "refs/heads/base" };

        Assert.True(DeletedUpstream.Is([topic], "topic", "base"));
        Assert.False(DeletedUpstream.Is([topic, new("base", RefKind.LocalBranch, "b1")], "topic", "base"));
    }

    [Fact]
    public void LongerNameOfGitStatus_IsTheSameUpstream() =>
        Assert.True(DeletedUpstream.Is([Topic, Main], "topic", "remotes/origin/topic"));

    [Fact]
    public void RemoteWithoutBranches_IsNotDeleted()
    {
        Assert.False(DeletedUpstream.Is([Topic], "topic", "origin/topic"));
        Assert.False(DeletedUpstream.Is([Topic, new("other/main", RefKind.RemoteBranch, "a1")], "topic", "origin/topic"));
    }

    [Fact]
    public void RemoteNameWithASlash_IsNotMixedWithAnotherRemote()
    {
        var topic = Topic with { Upstream = "team/a/topic", UpstreamRef = "refs/remotes/team/a/topic" };

        Assert.False(DeletedUpstream.Is([topic, new("team/b/main", RefKind.RemoteBranch, "a1")], "topic", "team/a/topic"));
        Assert.True(DeletedUpstream.Is([topic, new("team/a/main", RefKind.RemoteBranch, "a1")], "topic", "team/a/topic"));
    }

    [Fact]
    public void UnknownState_IsNotDeleted()
    {
        Assert.False(DeletedUpstream.Is([], "topic", "origin/topic"));
        Assert.False(DeletedUpstream.Is([Topic, Main], "topic", string.Empty));
        Assert.False(DeletedUpstream.Is([Topic with { Upstream = null, UpstreamRef = null }, Main], "topic", "origin/topic"));
    }

    [Fact]
    public void UpstreamChangedAfterTheRefsWereRead_IsNotDeleted() =>
        Assert.False(DeletedUpstream.Is([Topic, Main], "topic", "origin/other"));
}
