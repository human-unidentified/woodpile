using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RewriteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RewordHeadTests
{
    [Fact]
    public async Task RewordAsync_Head_UsesAmend()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        var operations = new RewriteOps(repo.Runner);

        await operations.RewordAsync(repo.RepoPath, Head(repo), "First amended\n", UnusedEditor, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["First amended"], Subjects(repo));
        Assert.Equal("one\n", ReadText(repo, "file.txt"));
    }

    [Fact]
    public async Task RewordAsync_Head_DoesNotIncludeStagedChanges()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("staged.txt", "staged\n");
        repo.Run("add", "staged.txt");
        var operations = new RewriteOps(repo.Runner);

        await operations.RewordAsync(repo.RepoPath, Head(repo), "First amended\n", UnusedEditor, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["First amended"], Subjects(repo));
        var changed = repo.Run("show", "--name-only", "--format=", Head(repo))
            .StandardOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["file.txt"], changed);
        Assert.Contains("A  staged.txt", repo.Run("status", "--porcelain").StandardOutput);
    }

    [Fact]
    public async Task RewordAsync_Head_KeepsTrackedAndUntrackedWorkingChanges()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("file.txt", "user edit\n");
        repo.WriteFile("notes.txt", "untracked\n");
        var operations = new RewriteOps(repo.Runner);

        await operations.RewordAsync(repo.RepoPath, Head(repo), "First rewritten\n", UnusedEditor, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["First rewritten"], Subjects(repo));
        Assert.Equal("user edit\n", ReadText(repo, "file.txt"));
        Assert.Equal("untracked\n", ReadText(repo, "notes.txt"));
        Assert.Equal(string.Empty, repo.Run("stash", "list").StandardOutput.Trim());
    }
}
