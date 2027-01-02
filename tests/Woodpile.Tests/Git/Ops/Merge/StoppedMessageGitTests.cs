using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class StoppedMessageGitTests
{
    private const string Message = "Subject\n\n#123 is the reason\n\n# Conflicts:\n#\tfrom an old commit\nend\n";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null)]
    [InlineData("scissors")]
    public async Task ContinueAsync_Rebase_KeepsHashLines(string? cleanup)
    {
        using var repo = CreateDivergedRepo();
        if (cleanup is not null)
        {
            repo.Run("config", "commit.cleanup", cleanup);
        }

        repo.Checkout("side");
        var operations = new MergeOps(repo.Runner);
        await operations.RebaseAsync(repo.RepoPath, "main", cancellationToken: Token);
        Resolve(repo);

        await operations.ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);

        Assert.Equal(Message, ReadMessage(repo, "HEAD"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("scissors")]
    public async Task ContinueAsync_CherryPick_KeepsHashLines(string? cleanup)
    {
        using var repo = CreateDivergedRepo();
        if (cleanup is not null)
        {
            repo.Run("config", "commit.cleanup", cleanup);
        }

        var operations = new MergeOps(repo.Runner);
        await operations.CherryPickAsync(repo.RepoPath, "side", cancellationToken: Token);
        Resolve(repo);

        await operations.ContinueAsync(repo.RepoPath, RepoState.CherryPicking, cancellationToken: Token);

        Assert.Equal(Message, ReadMessage(repo, "HEAD"));
    }

    [Fact]
    public async Task ReadPendingMessageAsync_CherryPickConflict_KeepsHashLines()
    {
        using var repo = CreateDivergedRepo();
        await new MergeOps(repo.Runner).CherryPickAsync(repo.RepoPath, "side", cancellationToken: Token);

        var shown = await MergeOps.ReadPendingMessageAsync(Path.Combine(repo.RepoPath, ".git"), Token);

        Assert.Equal(Message.TrimEnd(), shown);
    }

    [Fact]
    public async Task ContinueAsync_FixupConflict_KeepsHashLines()
    {
        using var repo = await StopAtFixupAsync();
        Resolve(repo);

        await new MergeOps(repo.Runner).ContinueAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);

        Assert.Equal(Message, ReadMessage(repo, "HEAD"));
    }

    [Fact]
    public async Task SkipAsync_LastFixup_KeepsHashLines()
    {
        using var repo = await StopAtFixupAsync();

        await new MergeOps(repo.Runner).SkipAsync(repo.RepoPath, RepoState.Rebasing, cancellationToken: Token);

        Assert.Equal(Message, ReadMessage(repo, "HEAD"));
        Assert.Equal("base", ReadMessage(repo, "HEAD^").Trim());
        Assert.Empty(repo.Run("status", "--porcelain").StandardOutput);
    }

    // "side" has one commit with "#" lines, which conflicts with "main".
    private static TempRepo CreateDivergedRepo()
    {
        var repo = new TempRepo();
        repo.WriteFile("f.txt", "base\n");
        repo.Commit("base");
        repo.Run("checkout", "--quiet", "-b", "side");
        CommitExact(repo, "side\n", Message);
        repo.Checkout("main");
        repo.WriteFile("f.txt", "main\n");
        repo.Commit("main");
        return repo;
    }

    // The plan applies a good fixup and then a fixup that conflicts, because its parent is dropped.
    private static async Task<TempRepo> StopAtFixupAsync()
    {
        var repo = new TempRepo();
        repo.WriteFile("f.txt", "base\n");
        repo.Commit("base");
        var baseSha = Head(repo);
        CommitExact(repo, "one\n", Message);
        var first = Head(repo);
        repo.WriteFile("g.txt", "good\n");
        repo.Commit("good fixup");
        var good = Head(repo);
        CommitExact(repo, "two\n", "dropped");
        var dropped = Head(repo);
        CommitExact(repo, "three\n", "bad fixup");
        var plan = new RebasePlan(
            baseSha,
            [
                new RebaseStep(first, RebaseAction.Pick),
                new RebaseStep(good, RebaseAction.Fixup),
                new RebaseStep(dropped, RebaseAction.Drop),
                new RebaseStep(Head(repo), RebaseAction.Fixup),
            ]);

        await new RebasePlanOps(repo.Runner).RunAsync(repo.RepoPath, plan, AppExecutableLocator.Locate(), cancellationToken: Token);

        return repo;
    }

    private static void CommitExact(TempRepo repo, string content, string message)
    {
        repo.WriteFile("f.txt", content);
        repo.Run("add", "-A");
        repo.Run("commit", "--quiet", "--cleanup=verbatim", "-m", message);
    }

    private static void Resolve(TempRepo repo)
    {
        repo.WriteFile("f.txt", "resolved\n");
        repo.Run("add", "-A");
    }

    private static string Head(TempRepo repo) => repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

    private static string ReadMessage(TempRepo repo, string revision)
    {
        var commit = repo.Run("cat-file", "commit", revision).StandardOutput.ReplaceLineEndings("\n");
        return commit[(commit.IndexOf("\n\n", StringComparison.Ordinal) + 2)..];
    }
}
