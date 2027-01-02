using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RewriteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

/// <summary>The view can be older than the repository, so the operations ask git again before they change the history.</summary>
[Trait("Category", "Integration")]
public sealed class StaleViewGitTests
{
    [Theory]
    [InlineData("reword")]
    [InlineData("fixup")]
    [InlineData("drop")]
    public async Task HistoryEdit_OfACommitPushedAfterTheCheck_IsRefused(string action)
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("file.txt", "two\n");
        repo.Commit("Second");
        var head = Head(repo);
        var operations = new RewriteOps(repo.Runner);
        Assert.True((await operations.CheckEligibilityAsync(repo.RepoPath, head, TestContext.Current.CancellationToken)).CanRewrite);
        repo.Run("update-ref", "refs/remotes/origin/main", head);

        var executable = AppExecutableLocator.Locate();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => action switch
        {
            "reword" => operations.RewordAsync(repo.RepoPath, head, "New", executable, cancellationToken: TestContext.Current.CancellationToken),
            "fixup" => operations.FixupAsync(repo.RepoPath, head, executable, cancellationToken: TestContext.Current.CancellationToken),
            _ => operations.DropAsync(repo.RepoPath, head, executable, cancellationToken: TestContext.Current.CancellationToken),
        });

        Assert.Equal("Already pushed to a remote. Reword, Fixup and Drop are unavailable.", error.Message);
        Assert.Equal(head, Head(repo));
        Assert.Empty(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ContinueMerge_AfterTheMergeEndedInATerminal_CreatesNoCommit()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("file.txt", "two\n");
        repo.Run("add", "-A");
        var head = Head(repo);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.Merging, message: "Merge branch 'side'", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(head, Head(repo));
    }
}
