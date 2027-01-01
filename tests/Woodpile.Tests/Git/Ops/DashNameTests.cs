using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RemoteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

// Git porcelain cannot create a name with a leading dash, but plumbing, a clone or an old tool can.
[Trait("Category", "Integration")]
public sealed class DashNameTests
{
    private static TempRepo CreateRepo() =>
        SharedStart.Create(nameof(DashNameTests), repo =>
        {
            repo.WriteFile("file.txt", "content");
            repo.Commit("Base commit");
        });

    private static string Refs(TempRepo repo, string prefix) =>
        repo.Run("for-each-ref", "--format=%(refname)", prefix).StandardOutput.ReplaceLineEndings("\n").Trim();

    private static string Head(TempRepo repo) => repo.Run("symbolic-ref", "HEAD").StandardOutput.Trim();

    [Fact]
    public async Task RenameAsync_ToNameWithDash_IsRefusedAndKeepsBothBranches()
    {
        using var repo = CreateRepo();
        repo.Branch("topic");

        await Assert.ThrowsAsync<GitException>(() => new BranchOps(repo.Runner).RenameAsync(repo.RepoPath, "topic", "-f", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("refs/heads/main\nrefs/heads/topic", Refs(repo, "refs/heads"));
    }

    [Fact]
    public async Task RenameAsync_BranchNamedWithDash_Renames()
    {
        using var repo = CreateRepo();
        repo.Run("update-ref", "refs/heads/-x", "HEAD");

        await new BranchOps(repo.Runner).RenameAsync(repo.RepoPath, "-x", "topic", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("refs/heads/main\nrefs/heads/topic", Refs(repo, "refs/heads"));
    }

    [Fact]
    public async Task CreateAsync_NameOrStartPointWithDash_IsReadAsName()
    {
        using var repo = CreateRepo();
        repo.Run("update-ref", "refs/heads/-f", "HEAD");
        var operations = new BranchOps(repo.Runner);

        await Assert.ThrowsAsync<GitException>(() => operations.CreateAsync(repo.RepoPath, "-m", cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<GitException>(() => operations.CreateAndCheckoutAsync(repo.RepoPath, "-m", cancellationToken: TestContext.Current.CancellationToken));
        await operations.CreateAsync(repo.RepoPath, "from-dash", "-f", TestContext.Current.CancellationToken);

        Assert.Equal("refs/heads/-f\nrefs/heads/from-dash\nrefs/heads/main", Refs(repo, "refs/heads"));
    }

    [Fact]
    public async Task CreateAndCheckoutAsync_StartPointWithDash_KeepsLocalChanges()
    {
        using var repo = CreateRepo();
        repo.Run("update-ref", "refs/heads/-f", "HEAD");
        repo.WriteFile("file.txt", "local change");

        await new BranchOps(repo.Runner).CreateAndCheckoutAsync(repo.RepoPath, "topic", "-f", TestContext.Current.CancellationToken);

        Assert.Equal("refs/heads/topic", Head(repo));
        Assert.Equal("local change", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }

    [Fact]
    public async Task CheckoutAsync_BranchNamedWithDash_SwitchesToIt()
    {
        using var repo = CreateRepo();
        repo.Run("update-ref", "refs/heads/-f", "HEAD");
        repo.WriteFile("file.txt", "local change");

        await new BranchOps(repo.Runner).CheckoutAsync(repo.RepoPath, "-f", TestContext.Current.CancellationToken);

        Assert.Equal("refs/heads/-f", Head(repo));
        Assert.Equal("local change", File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt")));
    }

    [Fact]
    public async Task CheckoutRemoteAsLocalAsync_LocalNameWithDash_IsRefused()
    {
        using var repo = CreateRepo();
        repo.Run("remote", "add", "origin", "https://example.invalid/repo.git");
        repo.Run("update-ref", "refs/remotes/origin/main", "HEAD");

        await Assert.ThrowsAsync<GitException>(() =>
            new BranchOps(repo.Runner).CheckoutRemoteAsLocalAsync(repo.RepoPath, "-f", "origin/main", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("refs/heads/main", Refs(repo, "refs/heads"));
    }

    [Fact]
    public async Task CheckoutRemoteAsLocalAsync_RemoteNamedWithDash_Succeeds()
    {
        using var repo = CreateRepo();
        repo.Run("config", "remote.-x.url", "https://example.invalid/repo.git");
        repo.Run("config", "remote.-x.fetch", "+refs/heads/*:refs/remotes/-x/*");
        repo.Run("update-ref", "refs/remotes/-x/main", "HEAD");

        await new BranchOps(repo.Runner).CheckoutRemoteAsLocalAsync(repo.RepoPath, "topic", "-x/main", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("refs/heads/topic", Head(repo));
        Assert.Equal("-x", repo.Run("config", "branch.topic.remote").StandardOutput.Trim());
    }

    [Fact]
    public async Task TrackUntrackAndDeleteAsync_BranchNamedWithDash_Succeed()
    {
        using var repo = CreateRepo();
        repo.Run("update-ref", "refs/heads/-x", "HEAD");
        var operations = new BranchOps(repo.Runner);

        await operations.TrackAsync(repo.RepoPath, "-x", "main", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("refs/heads/main", repo.Run("config", "branch.-x.merge").StandardOutput.Trim());
        await operations.UntrackAsync(repo.RepoPath, "-x", cancellationToken: TestContext.Current.CancellationToken);
        await operations.DeleteAsync(repo.RepoPath, "-x", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("refs/heads/main", Refs(repo, "refs/heads"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Message")]
    public async Task CreateTag_NameWithDash_IsRefusedAndCreatesNoTag(string? message)
    {
        using var repo = CreateRepo();
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var operations = new TagOps(repo.Runner);

        await Assert.ThrowsAsync<GitException>(() => operations.CreateAsync(repo.RepoPath, "-f", sha, message, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(string.Empty, Refs(repo, "refs/tags"));
        Assert.False(await operations.IsValidNameAsync(repo.RepoPath, "-f", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DeleteTag_NameWithDash_Succeeds()
    {
        using var repo = CreateRepo();
        repo.Run("update-ref", "refs/tags/-l", "HEAD");

        await new TagOps(repo.Runner).DeleteAsync(repo.RepoPath, "-l", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(string.Empty, Refs(repo, "refs/tags"));
    }

    [Fact]
    public async Task PushAndDeleteRemoteTag_RemoteNamedWithDash_Succeed()
    {
        using var repo = CreateRepo();
        var barePath = CreateBareRemote();
        try
        {
            repo.Run("config", "remote.-x.url", barePath);
            repo.Run("tag", "v1");
            var operations = new TagOps(repo.Runner);

            await operations.PushAsync(repo.RepoPath, "-x", "v1", cancellationToken: TestContext.Current.CancellationToken);
            Assert.Contains("v1", (await repo.Runner.RunAsync(barePath, ["tag", "--list"], cancellationToken: TestContext.Current.CancellationToken)).StandardOutput);
            await operations.DeleteRemoteAsync(repo.RepoPath, "-x", "v1", repo.Run("rev-parse", "v1").StandardOutput.Trim(), cancellationToken: TestContext.Current.CancellationToken);

            Assert.DoesNotContain("v1", (await repo.Runner.RunAsync(barePath, ["tag", "--list"], cancellationToken: TestContext.Current.CancellationToken)).StandardOutput);
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }
}
