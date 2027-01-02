using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RemoteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

/// <summary>The cases of the two steps of a pull: a fetch and then a merge or a rebase.</summary>
[Trait("Category", "Integration")]
public sealed class PullTwoStepsGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly TempRepo _other = new();
    private readonly string _bare = CreateBareRemote();

    public PullTwoStepsGitTests() => SeedRemote(_repo, _other, _bare);

    public void Dispose()
    {
        _repo.Dispose();
        _other.Dispose();
        DeleteDirectory(_bare);
    }

    [Theory]
    [InlineData("--no-rebase", false)]
    [InlineData("--no-rebase", true)]
    [InlineData("--rebase", false)]
    [InlineData("--rebase", true)]
    public async Task Pull_Conflict_GivesTheResultOfGitPull(string strategy, bool autostash)
    {
        Push("file.txt", "remote");
        Commit(_repo, "file.txt", "local");
        if (autostash)
        {
            _repo.WriteFile("new.txt", "staged");
            _repo.Run("add", "new.txt");
        }

        await AssertLikeGitPullAsync(strategy, autostash);
    }

    [Theory]
    [InlineData("--ff-only")]
    [InlineData("--no-rebase")]
    [InlineData("--rebase")]
    public async Task Pull_AutostashThatConflicts_GivesTheResultOfGitPull(string strategy)
    {
        Push("file.txt", "remote");
        _repo.WriteFile("file.txt", "edited");

        await AssertLikeGitPullAsync(strategy, autostash: true);
    }

    [Theory]
    [InlineData("--no-rebase")]
    [InlineData("--rebase")]
    public async Task Pull_DirtyTreeOfAnotherFile_GivesTheResultOfGitPull(string strategy)
    {
        Push("remote.txt", "remote");
        Commit(_repo, "local.txt", "local");
        _repo.WriteFile("file.txt", "edited");

        await AssertLikeGitPullAsync(strategy, autostash: false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PullRebase_LocalChangesWithoutAutostash_IsRefusedBeforeTheFetch(bool staged)
    {
        Push("remote.txt", "remote");
        _repo.WriteFile("file.txt", "edited");
        if (staged)
        {
            _repo.Run("add", "file.txt");
        }

        var tracking = _repo.Run("rev-parse", "origin/main").StandardOutput;

        var error = await Assert.ThrowsAsync<GitException>(() => new RemoteOps(_repo.Runner).PullWithOptionsAsync(
            _repo.RepoPath, new PullOptions(Rebase: true), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("cannot pull with rebase", error.StandardError, StringComparison.Ordinal);
        Assert.Equal(tracking, _repo.Run("rev-parse", "origin/main").StandardOutput);
    }

    [Fact]
    public async Task Pull_CancelledBeforeTheMerge_KeepsTheBranchAndTheFiles()
    {
        Push("remote.txt", "remote");
        var head = _repo.Run("rev-parse", "HEAD").StandardOutput;
        using var cancellation = new CancellationTokenSource();
        var steps = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new RemoteOps(_repo.Runner).PullWithOptionsAsync(
            _repo.RepoPath, new PullOptions(), _ => cancellation.Cancel(), () => steps++, cancellation.Token));

        Assert.Equal(0, steps);
        Assert.Equal(head, _repo.Run("rev-parse", "HEAD").StandardOutput);
        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, "remote.txt")));
    }

    private async Task AssertLikeGitPullAsync(string strategy, bool autostash)
    {
        _repo.Run("config", "pull.autoStash", autostash ? "true" : "false");
        using var expected = new TempRepo();
        expected.CopyFrom(_repo.RepoPath);
        var error = Record.Exception(() => expected.Run("pull", strategy, "--progress"));

        var actual = await Record.ExceptionAsync(() => new RemoteOps(_repo.Runner).PullWithOptionsAsync(
            _repo.RepoPath, new PullOptions(Rebase: strategy == "--rebase", FastForwardOnly: strategy == "--ff-only")));

        // A conflict is a normal answer of Woodpile, and TempRepo.Run throws for it.
        var state = await new StatusParser(_repo.Runner).ReadStateAsync(_repo.RepoPath);
        if (state == RepoState.Clean)
        {
            Assert.Equal(error is null, actual is null);
        }

        Assert.Equal(await new StatusParser(expected.Runner).ReadStateAsync(expected.RepoPath), state);
        Assert.Equal(Describe(expected), Describe(_repo));
        Assert.Equal(File.ReadAllText(Path.Combine(expected.RepoPath, "file.txt")), File.ReadAllText(Path.Combine(_repo.RepoPath, "file.txt")));
    }

    private static string Describe(TempRepo repo) =>
        repo.Run("log", "--format=%s|%T").StandardOutput
        + repo.Run("status", "--porcelain=v2").StandardOutput
        + repo.Run("stash", "list", "--format=%gs").StandardOutput;

    private void Push(string path, string content)
    {
        Commit(_other, path, content);
        _other.Run("push", "--quiet", "origin", "main");
    }

    private static void Commit(TempRepo repo, string path, string content)
    {
        repo.WriteFile(path, content);
        repo.Commit($"Change {path}");
    }
}
