using Woodpile.Core.Tests.Fixtures;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;

namespace Woodpile.Core.Tests.Parsing;

public sealed class RefParserTests
{
    [Fact]
    public async Task ReadRefsAsync_ReturnsUpstreamBranchTagAndDetachedHead()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        repo.Run("config", "remote.origin.url", "https://example.invalid/repo.git");
        repo.Run("config", "remote.origin.fetch", "+refs/heads/*:refs/remotes/origin/*");
        repo.Run("update-ref", "refs/remotes/origin/main", "HEAD");
        repo.Run("branch", "--set-upstream-to=origin/main", "main");
        repo.WriteFile("file.txt", "two");
        repo.Commit("Ahead commit");
        repo.Branch("feature/no-upstream");
        repo.Run("tag", "v1.0");
        repo.Run("tag", "-a", "v2.0", "-m", "Annotated tag");

        var parser = new RefParser(repo.Runner);
        var refs = await parser.ReadRefsAsync(repo.RepoPath);

        var main = Assert.Single(refs, r => r.Kind == RefKind.LocalBranch && r.Name == "main");
        Assert.True(main.IsCurrent);
        Assert.Equal("origin/main", main.Upstream);
        Assert.Equal(1, main.Ahead);
        Assert.Equal(0, main.Behind);

        var feature = Assert.Single(refs, r => r.Kind == RefKind.LocalBranch && r.Name == "feature/no-upstream");
        Assert.Null(feature.Upstream);
        Assert.False(feature.IsCurrent);

        var remote = Assert.Single(refs, r => r.Kind == RefKind.RemoteBranch && r.Name == "origin/main");
        Assert.NotEqual(main.TargetSha, remote.TargetSha);

        var tag = Assert.Single(refs, r => r.Kind == RefKind.Tag && r.Name == "v1.0");
        Assert.Equal(main.TargetSha, tag.TargetSha);
        var annotated = Assert.Single(refs, r => r.Kind == RefKind.Tag && r.Name == "v2.0");
        Assert.Equal(main.TargetSha, annotated.TargetSha);
    }

    [Fact]
    public async Task ReadRefsSnapshotAsync_ReturnsRawOutputAndParsedRefs()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        repo.Branch("topic");
        repo.Run("tag", "v1.0");

        var parser = new RefParser(repo.Runner);
        var snapshot = await parser.ReadRefsSnapshotAsync(repo.RepoPath);

        Assert.Contains("refs/heads/main", snapshot.RawOutput);
        Assert.Contains("refs/heads/topic", snapshot.RawOutput);
        Assert.Contains("refs/tags/v1.0", snapshot.RawOutput);
        Assert.Equal(RefParser.ParseRefs(snapshot.RawOutput), snapshot.Refs);
        Assert.Equal(await parser.ReadRefsAsync(repo.RepoPath), snapshot.Refs);
    }

    [Fact]
    public async Task ReadHeadAsync_DetachedHead_ReportsDetachedWithSha()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        repo.Run("checkout", "--quiet", "--detach", "HEAD");

        var parser = new RefParser(repo.Runner);
        var head = await parser.ReadHeadAsync(repo.RepoPath);

        Assert.True(head.IsDetached);
        Assert.Null(head.Branch);
        Assert.NotNull(head.Sha);
        Assert.Equal(40, head.Sha!.Length);
    }

    [Fact]
    public async Task ReadHeadAsync_AttachedHead_ReportsBranchAndSha()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");

        var parser = new RefParser(repo.Runner);
        var head = await parser.ReadHeadAsync(repo.RepoPath);

        Assert.False(head.IsDetached);
        Assert.Equal("main", head.Branch);
        Assert.NotNull(head.Sha);
    }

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
