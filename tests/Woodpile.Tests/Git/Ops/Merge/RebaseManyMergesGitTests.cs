using System.Globalization;
using System.Text;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

/// <summary>The checks before "git pull --rebase" on a branch with many local merge commits.</summary>
[Trait("Category", "Integration")]
public sealed class RebaseManyMergesGitTests : IDisposable
{
    private const int Merges = 30;

    private readonly TempRepo _repo = new();
    private readonly TempRepo _other = new();
    private readonly string _remotePath = RemoteTestHelpers.CreateBareRemote();

    public RebaseManyMergesGitTests() => RemoteTestHelpers.SeedRemote(_repo, _other, _remotePath);

    public void Dispose()
    {
        _repo.Dispose();
        _other.Dispose();
        RemoteTestHelpers.DeleteDirectory(_remotePath);
    }

    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public async Task Check_StartsNoProcessPerCommit(string rebaseMerges)
    {
        _repo.Run("config", "rebase.rebaseMerges", rebaseMerges);
        PushBase();
        MergeSide(() => _repo.Run("mv", "old", "new"));
        AddMerges(Merges);
        PushFromOther(() => _other.Run("mv", "lib", "moved"));
        var log = new MemoryCommandLog();

        await CheckAsync(log);

        // Each merge brings two commits that the rebase replays.
        Assert.InRange(log.Entries.Count, 1, 2 * Merges);
    }

    [Fact]
    public async Task MergeWithItsOwnChanges_BetweenManyMerges_IsTheOnlyLoss()
    {
        PushBase();
        AddMerges(Merges / 2);
        MergeSide(() => _repo.WriteFile("side.txt", "side"), ownFile: "own.txt");
        AddMerges(Merges / 2, first: Merges);
        PushFromOther(() => _other.WriteFile("remote.txt", "remote"));

        var error = await Assert.ThrowsAsync<RebaseLossException>(() => CheckAsync());

        Assert.Equal("Merge side", Assert.Single(error.Loss.Commits).Subject);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FileOfAMergedBranch_InAFolderThatTheUpstreamRenamed_ProtectsTheIgnoredFile(bool collision)
    {
        PushBase();
        AddMerges(Merges / 2);
        MergeSide(() => AddIgnored(_repo, "old/target.local"));
        AddMerges(Merges / 2, first: Merges);
        PushFromOther(() => _other.Run("mv", "old", "new"));

        await AssertProtectedAsync(collision);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FileOfTheUpstream_InAFolderThatAMergedBranchRenamed_ProtectsTheIgnoredFile(bool collision)
    {
        PushBase();
        AddMerges(Merges / 2);
        MergeSide(() => _repo.Run("mv", "old", "new"));
        AddMerges(Merges / 2, first: Merges);
        PushFromOther(() => AddIgnored(_other, "old/target.local"));

        await AssertProtectedAsync(collision);
    }

    private async Task AssertProtectedAsync(bool collision)
    {
        _repo.WriteFile(collision ? "new/target.local" : "new/other.local", "local bytes");

        var error = await Record.ExceptionAsync(() => CheckAsync());

        if (collision)
        {
            Assert.Contains("new/target.local", Assert.IsType<InvalidOperationException>(error).Message);
        }
        else
        {
            Assert.Null(error);
        }
    }

    private static void AddIgnored(TempRepo repo, string path)
    {
        repo.WriteFile(path, "incoming");
        repo.Run("add", "-f", "--", path);
    }

    private void PushBase()
    {
        _repo.WriteFile(".gitignore", "*.local\n");
        _repo.WriteFile("old/tracked.txt", "tracked\n");
        _repo.WriteFile("lib/library.txt", "library\n");
        _repo.Commit("Add folders");
        _repo.Run("push", "--quiet", "origin", "main");
        _other.Run("pull", "--quiet", "origin", "main");
    }

    private void PushFromOther(Action change)
    {
        change();
        _other.Commit("Change the upstream");
        _other.Run("push", "--quiet", "origin", "main");
    }

    private void MergeSide(Action change, string? ownFile = null)
    {
        _repo.Run("switch", "--quiet", "-c", "side");
        change();
        _repo.Commit("Add side");
        _repo.Run("switch", "--quiet", "main");
        _repo.Run("merge", "--quiet", "--no-ff", "--no-commit", "side");
        if (ownFile is not null)
        {
            _repo.WriteFile(ownFile, "own");
        }

        _repo.Commit("Merge side");
    }

    /// <summary>Each merge has one commit on each side. "git fast-import" makes them all in one process.</summary>
    private void AddMerges(int count, int first = 0)
    {
        var input = new StringBuilder();
        var tip = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        for (var index = first; index < first + count; index++)
        {
            var mark = (index * 3) + 1;
            AddCommit("topic", mark, $"from {tip}\n", $"work/topic{index}.txt");
            AddCommit("main", mark + 1, $"from {tip}\n", $"work/main{index}.txt");
            AddCommit("main", mark + 2, $"from :{mark + 1}\nmerge :{mark}\n", $"work/topic{index}.txt");
            tip = $":{mark + 2}";
        }

        _repo.Runner.RunAsync(_repo.RepoPath, ["fast-import", "--quiet", "--force"], new GitOptions { StandardInput = input.ToString() })
            .GetAwaiter().GetResult();
        _repo.Run("reset", "--quiet", "--hard");

        void AddCommit(string branch, int mark, string parents, string path) =>
            input.Append(CultureInfo.InvariantCulture, $"commit refs/heads/{branch}\nmark :{mark}\ncommitter Test <test@example.com> {1700000000 + mark} +0000\n")
                .Append(CultureInfo.InvariantCulture, $"data {path.Length}\n{path}\n{parents}M 100644 inline {path}\ndata {path.Length}\n{path}\n");
    }

    private async Task CheckAsync(MemoryCommandLog? log = null)
    {
        var git = await new GitLocator().LocateAsync();
        var runner = new GitRunner(git.ExecutablePath, log, version: GitVersion.Parse(git.Version));
        await new PullCheck(runner).RunAsync(
            _repo.RepoPath, rebase: true, source: null, expectedUpstream: null, confirmedLosses: null, onOutput: null,
            rebasing: true, "pull", CancellationToken.None);
    }
}
