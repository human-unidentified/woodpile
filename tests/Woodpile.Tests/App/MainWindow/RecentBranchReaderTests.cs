using Woodpile.App.ViewModels;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class RecentBranchReaderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-branch-").FullName;

    public void Dispose() => TestDirectory.Delete(_folder);

    [Fact]
    public void Branch()
    {
        WriteHead(Path.Combine(_folder, ".git"), "ref: refs/heads/feat/orders\n");

        Assert.Equal("feat/orders", RecentBranchReader.Read(_folder));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(64)]
    public void Detached(int length)
    {
        WriteHead(Path.Combine(_folder, ".git"), new string('a', length) + "\n");

        Assert.Equal("detached HEAD", RecentBranchReader.Read(_folder));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WorktreeFile(bool relative)
    {
        var gitDir = Path.Combine(_folder, "main", ".git", "worktrees", "api");
        WriteHead(gitDir, "ref: refs/heads/fix/api\n");
        var worktree = Directory.CreateDirectory(Path.Combine(_folder, "api")).FullName;
        File.WriteAllText(Path.Combine(worktree, ".git"), $"gitdir: {(relative ? "../main/.git/worktrees/api" : gitDir)}\n");

        Assert.Equal("fix/api", RecentBranchReader.Read(worktree));
    }

    // With the reftable format, HEAD is a placeholder and the branch is in the table.
    [Theory]
    [InlineData("ref: refs/heads/.invalid")]
    [InlineData("ref: refs/tags/v1")]
    [InlineData("something else")]
    [InlineData("")]
    public void Reftable_GivesNothing(string head)
    {
        WriteHead(Path.Combine(_folder, ".git"), head);

        Assert.Null(RecentBranchReader.Read(_folder));
    }

    [Fact]
    public void MissingFolder_GivesNothing() => Assert.Null(RecentBranchReader.Read(Path.Combine(_folder, "gone")));

    [Fact]
    public async Task ReadAll_RunsFourReadsAtOnceAndStopsWhenCanceled()
    {
        using var release = new ManualResetEventSlim();
        using var fourStarted = new CountdownEvent(4);
        using var cancel = new CancellationTokenSource();
        var started = 0;
        var found = 0;

        var reading = RecentBranchReader.ReadAllAsync(
            ["1", "2", "3", "4", "5", "6"],
            _ =>
            {
                if (Interlocked.Increment(ref started) <= 4)
                {
                    fourStarted.Signal();
                }

                release.Wait(CancellationToken.None);
                return "main";
            },
            (_, _) => Interlocked.Increment(ref found),
            cancel.Token);
        Assert.True(fourStarted.Wait(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));

        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);

        Assert.Equal(4, Volatile.Read(ref started));
        Assert.Equal(0, Volatile.Read(ref found));
        release.Set();
    }

    private static void WriteHead(string gitDir, string head)
    {
        Directory.CreateDirectory(gitDir);
        File.WriteAllText(Path.Combine(gitDir, "HEAD"), head);
    }
}
