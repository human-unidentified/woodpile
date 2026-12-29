using Woodpile.Git.Model;
using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class RefParserTests
{
    [Fact]
    public void ParseRefs_ParsesAheadBehindAndTag()
    {
        const string sha = "0123456789abcdef0123456789abcdef01234567";
        const string tagObject = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var output =
            $"refs/heads/main\0{sha}\0\0refs/remotes/origin/main\0ahead 2, behind 5\0*\n" +
            $"refs/heads/other\0{sha}\0\0\0behind 3\0 \n" +
            $"refs/tags/v1\0{sha}\0\0\0\0 \n" +
            $"refs/tags/v2\0{tagObject}\0{sha}\0\0\0 \n";

        var refs = RefParser.ParseRefs(output);

        Assert.Equal(4, refs.Count);
        Assert.Equal(2, refs[0].Ahead);
        Assert.Equal(5, refs[0].Behind);
        Assert.Equal("origin/main", refs[0].Upstream);
        Assert.True(refs[0].IsCurrent);
        Assert.Equal(0, refs[1].Ahead);
        Assert.Equal(3, refs[1].Behind);
        Assert.Null(refs[1].Upstream);
        Assert.Equal(RefKind.Tag, refs[2].Kind);
        Assert.Equal("v1", refs[2].Name);
        Assert.Equal(sha, refs[2].TargetSha);
        Assert.Equal(RefKind.Tag, refs[3].Kind);
        Assert.Equal(sha, refs[3].TargetSha);
    }

    [Fact]
    public void ParseRefs_LocalBranchUpstream_KeepsFullRefName()
    {
        const string sha = "0123456789abcdef0123456789abcdef01234567";
        var output = $"refs/heads/topic\0{sha}\0\0refs/heads/main\0\0 \n";

        var refs = RefParser.ParseRefs(output);

        var branch = Assert.Single(refs);
        Assert.Equal("main", branch.Upstream);
        Assert.Equal("refs/heads/main", branch.UpstreamRef);
    }

    [Fact]
    public void ParseRefs_GoneUpstreamHasNoCounts()
    {
        const string sha = "0123456789abcdef0123456789abcdef01234567";
        var output = $"refs/heads/deleted\0{sha}\0\0refs/remotes/origin/deleted\0gone\0 \n";

        var refs = RefParser.ParseRefs(output);

        var branch = Assert.Single(refs);
        Assert.Equal("origin/deleted", branch.Upstream);
        Assert.Equal(0, branch.Ahead);
        Assert.Equal(0, branch.Behind);
    }

    [Fact]
    public void ParseHead_AttachedHead_ReturnsBranchAndSha()
    {
        const string sha = "0123456789abcdef0123456789abcdef01234567";
        var head = RefParser.ParseHead($"# branch.oid {sha}\0# branch.head main\0# branch.upstream origin/main\0# branch.ab +1 -0\0");

        Assert.False(head.IsDetached);
        Assert.Equal("main", head.Branch);
        Assert.Equal(sha, head.Sha);
    }

    [Fact]
    public void ParseHead_DetachedHead_ReturnsDetachedWithSha()
    {
        const string sha = "0123456789abcdef0123456789abcdef01234567";
        var head = RefParser.ParseHead($"# branch.oid {sha}\0# branch.head (detached)\0");

        Assert.True(head.IsDetached);
        Assert.Null(head.Branch);
        Assert.Equal(sha, head.Sha);
    }

    [Fact]
    public void ParseHead_InitialHead_ReturnsBranchWithNoSha()
    {
        var head = RefParser.ParseHead("# branch.oid (initial)\0# branch.head main\0");

        Assert.False(head.IsDetached);
        Assert.Equal("main", head.Branch);
        Assert.Null(head.Sha);
    }

    [Theory]
    [InlineData("ahead 2, behind 5", 2, 5)]
    [InlineData("behind 3", 0, 3)]
    [InlineData("ahead 1", 1, 0)]
    [InlineData("gone", 0, 0)]
    [InlineData("", 0, 0)]
    public void ParseTrack_ReturnsAheadAndBehind(string track, int ahead, int behind)
    {
        Assert.Equal((ahead, behind), RefParser.ParseTrack(track));
    }
}
