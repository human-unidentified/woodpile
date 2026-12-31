using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class UpstreamRewriteGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly TempRepo _other = new();
    private readonly string _remotePath = RemoteTestHelpers.CreateBareRemote();

    public UpstreamRewriteGitTests() => RemoteTestHelpers.SeedRemote(_repo, _other, _remotePath);

    public void Dispose()
    {
        _repo.Dispose();
        _other.Dispose();
        RemoteTestHelpers.DeleteDirectory(_remotePath);
    }

    [Fact]
    public async Task ForcePush_IsFoundAndNothingChanges()
    {
        RewrittenUpstream.Create(_repo, _other);
        _repo.WriteFile("file.txt", "not committed");
        var before = Snapshot();

        var info = await ReadAsync();

        Assert.NotNull(info);
        Assert.Equal(("origin/main", 2, 1, 1), (info.Upstream, info.Ahead, info.Behind, info.Equivalent));
        Assert.Empty(info.Removed);
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData("false", new[] { "Add b", "Merge side" })]
    [InlineData("true", new[] { "Add b" })]
    [InlineData("rebase-cousins", new[] { "Add b" })]
    public async Task Removed_ListsTheOldUpstreamCommitsAndTheMergesThatTheRebaseDoesNotKeep(string rebaseMerges, string[] removed)
    {
        _repo.Run("config", "rebase.rebaseMerges", rebaseMerges);
        RewrittenUpstream.Create(_repo, _other, dropSecond: true);
        _repo.Run("checkout", "--quiet", "-b", "side", "HEAD~1");
        RewrittenUpstream.Commit(_repo, "s");
        _repo.Checkout("main");
        _repo.Run("merge", "--quiet", "--no-ff", "-m", "Merge side", "side");

        var info = await ReadAsync();

        Assert.NotNull(info);
        Assert.Equal((5, 1, 1), (info.Ahead, info.Behind, info.Equivalent));
        Assert.Equal(removed, info.Removed.Select(commit => commit.Subject).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task LocalReword_IsNoRewrite()
    {
        RewrittenUpstream.Commit(_repo, "a");
        _repo.Run("push", "--quiet", "origin", "main");
        _repo.Run("commit", "--quiet", "--amend", "-m", "Add a, reworded here");
        _other.Run("pull", "--quiet", "origin", "main");
        RewrittenUpstream.Commit(_other, "remote");
        _other.Run("push", "--quiet", "origin", "main");
        _repo.Run("fetch", "--quiet");

        Assert.Null(await ReadAsync());
    }

    [Fact]
    public async Task CommitThatTheUpstreamAlsoGot_IsNoRewrite()
    {
        RewrittenUpstream.Commit(_repo, "local");
        RewrittenUpstream.Commit(_other, "remote");
        RewrittenUpstream.Commit(_other, "local");
        _other.Run("push", "--quiet", "origin", "main");
        _repo.Run("fetch", "--quiet");

        Assert.Null(await ReadAsync());
    }

    [Fact]
    public async Task UpstreamOutsideTheUsualNamespaces_KeepsItsFullName()
    {
        _repo.Run("config", "core.logAllRefUpdates", "always");
        _repo.Run("config", "remote.origin.fetch", "+refs/heads/*:refs/x/*");
        _repo.Run("fetch", "--quiet");
        RewrittenUpstream.Create(_repo, _other);

        Assert.Equal("refs/x/main", (await ReadAsync())?.Upstream);
    }

    [Fact]
    public async Task Divergence_WithoutAnEqualPatch_IsNoRewrite()
    {
        RewrittenUpstream.Commit(_other, "remote");
        _other.Run("push", "--quiet", "origin", "main");
        _repo.Run("fetch", "--quiet");
        Assert.Null(await ReadAsync());

        RewrittenUpstream.Commit(_repo, "local");

        Assert.Null(await ReadAsync());
    }

    [Theory]
    [InlineData("checkout", "--quiet", "--detach")]
    [InlineData("branch", "--unset-upstream")]
    [InlineData("update-ref", "-d", "refs/remotes/origin/main")]
    public async Task NoUpstream_IsNoRewrite(params string[] command)
    {
        RewrittenUpstream.Create(_repo, _other);
        _repo.Run(command);

        Assert.Null(await ReadAsync());
        Assert.Null(await ReadAsync(("origin", "main")));
    }

    [Fact]
    public async Task Source_CountsOnlyWhenItIsTheUpstream()
    {
        RewrittenUpstream.Create(_repo, _other);
        _repo.Run("push", "--quiet", "origin", "origin/main:refs/heads/copy");
        _repo.Run("fetch", "--quiet");

        Assert.NotNull(await ReadAsync(("origin", "main")));
        Assert.Null(await ReadAsync(("origin", "copy")));
    }

    [Fact]
    public async Task LocalUpstream_IsRead()
    {
        _repo.Run("checkout", "--quiet", "-b", "topic");
        _repo.Run("branch", "--quiet", "--set-upstream-to=main");
        _repo.Checkout("main");
        RewrittenUpstream.Commit(_repo, "a");
        _repo.Checkout("topic");
        _repo.Run("merge", "--quiet", "--ff-only", "main");
        RewrittenUpstream.Commit(_repo, "local");
        _repo.Checkout("main");
        _repo.Run("commit", "--quiet", "--amend", "-m", RewrittenUpstream.Reworded);
        _repo.Checkout("topic");

        var info = await ReadAsync();

        Assert.Equal(("main", 1), (info?.Upstream, info?.Equivalent));
    }

    private async Task<UpstreamRewriteInfo?> ReadAsync((string Remote, string Branch)? source = null)
    {
        var git = await new GitLocator().LocateAsync();
        var runner = new GitRunner(git.ExecutablePath, version: GitVersion.Parse(git.Version));
        return await new UpstreamRewriteOps(runner).ReadAsync(_repo.RepoPath, source);
    }

    private string Snapshot() => string.Join(
        '\n',
        _repo.Run("for-each-ref").StandardOutput,
        _repo.Run("rev-parse", "HEAD").StandardOutput,
        _repo.Run("status", "--porcelain=v2").StandardOutput,
        File.ReadAllText(Path.Combine(_repo.RepoPath, ".git", "FETCH_HEAD")),
        File.Exists(Path.Combine(_repo.RepoPath, ".git", "ORIG_HEAD")));
}
