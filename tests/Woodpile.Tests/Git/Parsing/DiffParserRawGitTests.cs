using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class DiffParserRawGitTests
{
    [Fact]
    public async Task ReadCommitFileChanges_ReturnsFullObjectIdsForRenameAndDelete()
    {
        using var repo = new TempRepo();
        repo.Run("config", "--local", "core.autocrlf", "false");
        repo.WriteFile("rename-me.txt", "one\ntwo\nthree\nfour\nfive\n");
        repo.WriteFile("delete-me.txt", "gone\n");
        repo.Commit("First");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var oldRenameOid = repo.Run("rev-parse", "HEAD:rename-me.txt").StandardOutput.Trim();
        var oldDeleteOid = repo.Run("rev-parse", "HEAD:delete-me.txt").StandardOutput.Trim();
        repo.Run("mv", "rename-me.txt", "renamed.txt");
        repo.WriteFile("renamed.txt", "one\ntwo\nthree\nfour\nfive\nsix\n");
        File.Delete(Path.Combine(repo.RepoPath, "delete-me.txt"));
        repo.Commit("Second");
        var second = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var newRenameOid = repo.Run("rev-parse", "HEAD:renamed.txt").StandardOutput.Trim();
        var parser = new DiffParser(new GitRunner(repo.Runner.ExecutablePath));

        var changes = await parser.ReadCommitFileChangesAsync(repo.RepoPath, second, TestContext.Current.CancellationToken);

        var renamed = changes.Single(change => change.Path == "renamed.txt");
        Assert.Equal(FileChangeStatus.Renamed, renamed.Status);
        Assert.Equal("rename-me.txt", renamed.OldPath);
        Assert.Equal(oldRenameOid, renamed.OldOid);
        Assert.Equal(newRenameOid, renamed.NewOid);
        Assert.Equal(oldRenameOid.Length, renamed.OldOid!.Length);
        Assert.Equal(newRenameOid.Length, renamed.NewOid!.Length);
        Assert.Equal("100644", renamed.OldMode);
        Assert.Equal("100644", renamed.NewMode);

        var deleted = changes.Single(change => change.Path == "delete-me.txt");
        Assert.Equal(FileChangeStatus.Deleted, deleted.Status);
        Assert.Equal(oldDeleteOid, deleted.OldOid);
        Assert.Null(deleted.NewOid);
        Assert.Equal("100644", deleted.OldMode);
        Assert.Null(deleted.NewMode);

        var previous = await parser.ReadComparisonFileChangesAsync(repo.RepoPath, first, second, TestContext.Current.CancellationToken);
        var compared = previous.Single(change => change.Path == "renamed.txt");
        Assert.Equal(oldRenameOid, compared.OldOid);
        Assert.Equal(newRenameOid, compared.NewOid);
        Assert.Equal(oldRenameOid.Length, compared.OldOid!.Length);
    }
}
