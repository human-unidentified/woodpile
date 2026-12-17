using Woodpile.Core.Ops;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Ops;

public sealed class CommitOpsTests
{
    [Fact]
    public async Task CommitAndAmend_WorkWithStandardInputMessage()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Run("add", "file.txt");
        var commits = new CommitOps(repo.Runner);

        await commits.CommitAsync(repo.RepoPath, "Initial subject\n\nBody line");
        Assert.Equal("Initial subject\n\nBody line", await commits.ReadLastCommitMessageAsync(repo.RepoPath));
        Assert.False(await commits.IsHeadOnRemoteAsync(repo.RepoPath));

        repo.WriteFile("file.txt", "changed");
        repo.Run("add", "file.txt");
        await commits.CommitAsync(repo.RepoPath, "Amended subject", amend: true);
        Assert.Equal("Amended subject", await commits.ReadLastCommitMessageAsync(repo.RepoPath));
        Assert.Equal(1, int.Parse(repo.Run("rev-list", "--count", "HEAD").StandardOutput.Trim()));
    }
}
