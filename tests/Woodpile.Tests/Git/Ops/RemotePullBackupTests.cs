using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RemoteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RemotePullBackupTests
{
    public enum PullKind
    {
        Upstream,
        Named,
    }

    [Theory]
    [InlineData(PullKind.Upstream)]
    [InlineData(PullKind.Named)]
    public async Task PullRebase_RewritesLocalCommit_KeepsBackupOfOldHead(PullKind kind)
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("remote.txt", "remote");
            other.Commit("Remote commit");
            other.Run("push", "--quiet", "origin", "main");
            repo.WriteFile("local.txt", "local");
            repo.Commit("Local commit");
            var oldHead = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

            await PullAsync(repo, kind);

            Assert.NotEqual(oldHead, repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
            var backups = await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken);
            var backup = Assert.Single(backups);
            Assert.Equal(oldHead, backup.Sha);
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Theory]
    [InlineData(PullKind.Upstream)]
    [InlineData(PullKind.Named)]
    public async Task PullRebase_NothingNew_LeavesNoBackup(PullKind kind)
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, barePath);

            await PullAsync(repo, kind);

            Assert.Empty(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Theory]
    [InlineData(PullKind.Upstream)]
    [InlineData(PullKind.Named)]
    public async Task PullRebase_FastForwardOnly_LeavesNoBackup(PullKind kind)
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("remote.txt", "remote");
            other.Commit("Remote commit");
            other.Run("push", "--quiet", "origin", "main");
            var remoteSha = other.Run("rev-parse", "HEAD").StandardOutput.Trim();

            await PullAsync(repo, kind);

            Assert.Equal(remoteSha, repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
            Assert.Empty(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Theory]
    [InlineData(PullKind.Upstream)]
    [InlineData(PullKind.Named)]
    public async Task PullRebase_ConflictStopsRebase_KeepsBackup(PullKind kind)
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("file.txt", "remote");
            other.Commit("Remote change");
            other.Run("push", "--quiet", "origin", "main");
            repo.WriteFile("file.txt", "local");
            repo.Commit("Local change");
            var oldHead = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

            await PullAsync(repo, kind);

            Assert.Equal(RepoState.Rebasing, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken));
            var backup = Assert.Single(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
            Assert.Equal(oldHead, backup.Sha);
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    [Fact]
    public async Task PullMerge_RewritesNothing_LeavesNoBackup()
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var barePath = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, barePath);
            other.WriteFile("remote.txt", "remote");
            other.Commit("Remote commit");
            other.Run("push", "--quiet", "origin", "main");

            await new RemoteOps(repo.Runner).PullWithOptionsAsync(repo.RepoPath, new PullOptions(), cancellationToken: TestContext.Current.CancellationToken);

            Assert.Empty(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        }
        finally
        {
            DeleteDirectory(barePath);
        }
    }

    private static async Task PullAsync(TempRepo repo, PullKind kind)
    {
        var remote = new RemoteOps(repo.Runner);
        if (kind == PullKind.Upstream)
        {
            await remote.PullWithOptionsAsync(repo.RepoPath, new PullOptions(Rebase: true));
        }
        else
        {
            await remote.PullWithOptionsAsync(repo.RepoPath, new PullOptions("origin", "main", Rebase: true));
        }
    }
}
