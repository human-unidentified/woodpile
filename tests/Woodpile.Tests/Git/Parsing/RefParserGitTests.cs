using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class RefParserGitTests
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
    public async Task ReadHeadAsync_UnbornHead_ReportsBranchWithNoSha()
    {
        using var repo = new TempRepo();
        var parser = new RefParser(repo.Runner);

        var head = await parser.ReadHeadAsync(repo.RepoPath);

        Assert.False(head.IsDetached);
        Assert.Equal("main", head.Branch);
        Assert.Null(head.Sha);
    }

    [Fact]
    public async Task ReadHeadAsync_UsesOneGitCommand()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        var log = new MemoryCommandLog();
        var parser = new RefParser(new Woodpile.Git.Running.GitRunner(repo.Runner.ExecutablePath, log));

        await parser.ReadHeadAsync(repo.RepoPath);

        var entry = Assert.Single(log.Entries);
        Assert.Contains("status", entry.Arguments);
        Assert.Contains("--porcelain=v2", entry.Arguments);
        Assert.Contains("--branch", entry.Arguments);
    }
}
