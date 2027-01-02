using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

// Windows does not delete a file that another handle holds without FileShare.Delete.
// A rebase is not in the abort test: git itself exits with 1 when it cannot delete its folder.
[Trait("Category", "Integration")]
public sealed class AbortHeldFileGitTests
{
    [Theory]
    [InlineData(RepoState.Merging, "MERGE_HEAD")]
    [InlineData(RepoState.CherryPicking, "CHERRY_PICK_HEAD")]
    [InlineData(RepoState.Reverting, "REVERT_HEAD")]
    public async Task AbortAsync_AStateFileThatCannotBeDeleted_Fails(RepoState state, string heldFile)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = new TempRepo();
        var operations = new MergeOps(repo.Runner);
        await StartConflictAsync(repo, operations, state);
        using var held = new FileStream(Path.Combine(repo.RepoPath, ".git", heldFile), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => operations.AbortAsync(repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("Git could not finish the abort. Try again.", error.Message);
    }

    [Theory]
    [InlineData(RepoState.Merging, "MERGE_HEAD")]
    [InlineData(RepoState.CherryPicking, "CHERRY_PICK_HEAD")]
    [InlineData(RepoState.Reverting, "REVERT_HEAD")]
    [InlineData(RepoState.Rebasing, "rebase-merge/onto")]
    public async Task Readers_ShareTheDeleteOfAStateFile(RepoState state, string file)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = new TempRepo();
        await StartConflictAsync(repo, new MergeOps(repo.Runner), state);
        var gitDir = Path.Combine(repo.RepoPath, ".git");
        var identities = new OperationIdentityReader(repo.Runner);
        var infos = new OperationInfoReader(repo.Runner);
        var identity = await identities.ReadAsync(repo.RepoPath, gitDir, state, TestContext.Current.CancellationToken);
        var info = await infos.ReadAsync(repo.RepoPath, state, gitDir, TestContext.Current.CancellationToken);

        // A handle that deletes on close lets only readers with FileShare.Delete open the file.
        using var deleting = new FileStream(
            Path.Combine(gitDir, file), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.DeleteOnClose);

        Assert.Equal(identity, await identities.ReadAsync(repo.RepoPath, gitDir, state, TestContext.Current.CancellationToken));
        Assert.Equal(info, await infos.ReadAsync(repo.RepoPath, state, gitDir, TestContext.Current.CancellationToken));
    }

    private static async Task StartConflictAsync(TempRepo repo, MergeOps operations, RepoState state)
    {
        Commit("base");
        repo.Run("switch", "--quiet", "-c", "feature");
        var feature = Commit("feature");
        repo.Checkout("main");
        var first = Commit("main");
        Commit("second");
        await (state switch
        {
            RepoState.Merging => operations.MergeAsync(repo.RepoPath, "feature"),
            RepoState.CherryPicking => operations.CherryPickAsync(repo.RepoPath, feature),
            RepoState.Reverting => operations.RevertAsync(repo.RepoPath, first),
            _ => operations.RebaseAsync(repo.RepoPath, "feature"),
        });
        Assert.Equal(state, await new StatusParser(repo.Runner).ReadStateAsync(repo.RepoPath));

        string Commit(string content)
        {
            repo.WriteFile("file.txt", content);
            repo.Commit(content);
            return repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        }
    }
}
