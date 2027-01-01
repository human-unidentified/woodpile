using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RewriteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RemoteBranchMenuActionsTests
{
    [Theory]
    [InlineData(ResetMode.Soft)]
    [InlineData(ResetMode.Mixed)]
    [InlineData(ResetMode.Hard)]
    public async Task ResetToRemoteBranchRef_MovesHeadAndKeepsChangesByMode(ResetMode mode)
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var remoteTip = Head(repo);
        repo.Run("update-ref", "refs/remotes/origin/feature", remoteTip);
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");

        var backup = await new RewriteOps(repo.Runner).ResetWithBackupAsync(repo.RepoPath, "refs/remotes/origin/feature", mode, TestContext.Current.CancellationToken);

        Assert.Equal(remoteTip, Head(repo));
        Assert.StartsWith("refs/woodpile/backup/", backup.RefName);
        var content = File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt"));
        Assert.Equal(mode == ResetMode.Hard ? "one\n" : "two\n", content);
        var staged = repo.Run("diff", "--cached", "--name-only").StandardOutput.Trim();
        Assert.Equal(mode == ResetMode.Soft ? "file.txt" : string.Empty, staged);
    }

    [Theory]
    [InlineData("git@github.com:team/repo.git", "https://github.com/team/repo/compare/main...feature%2Fx?expand=1")]
    [InlineData("ssh://tfs.example.com:22/tfs/Coll/Project/_git/repo", "https://tfs.example.com/tfs/Coll/Project/_git/repo/pullrequestcreate?sourceRef=feature%2Fx&targetRef=main")]
    public async Task PullRequestUrl_FromRealRemoteConfig(string remoteUrl, string expected)
    {
        using var repo = new TempRepo();
        repo.Run("remote", "add", "origin", remoteUrl);

        var read = await new RemoteOps(repo.Runner).ReadRemoteUrlAsync(repo.RepoPath, "origin", TestContext.Current.CancellationToken);
        var web = RemoteOps.ToWebUrl(read);

        Assert.NotNull(web);
        Assert.Equal(expected, RemoteOps.ToPullRequestUrl(web, "feature/x", "main"));
    }
}
