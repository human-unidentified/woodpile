using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class RepoSessionTests
{
    [Fact]
    public async Task OpenAsync_ExposesRepositoryReadOperations()
    {
        using var repo = new TempRepo();
        repo.WriteFile("tracked.txt", "one\n");
        repo.Commit("Base commit");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Path.GetFullPath(repo.RepoPath), session.RepoPath);
        Assert.True(Directory.Exists(session.GitDir));
        Assert.True(Directory.Exists(session.CommonDir));

        var refs = await session.ReadRefsAsync(TestContext.Current.CancellationToken);
        Assert.Contains(refs, r => r.Kind == RefKind.LocalBranch && r.Name == "main" && r.IsCurrent);

        var headInfo = await session.ReadHeadAsync(TestContext.Current.CancellationToken);
        Assert.False(headInfo.IsDetached);
        Assert.Equal("main", headInfo.Branch);
        Assert.Equal(head, headInfo.Sha);

        var status = await session.ReadStatusAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("main", status.Branch);
        Assert.Equal(RepoState.Clean, status.State);
        Assert.Empty(status.Changes);

        var history = new List<Commit>();
        await foreach (var commit in session.ReadHistoryAsync(HistoryScope.AllBranches, TestContext.Current.CancellationToken))
        {
            history.Add(commit);
        }

        var commitFromLog = Assert.Single(history);
        Assert.Equal("Base commit", commitFromLog.Subject);
        Assert.Equal("Base commit", await session.ReadBodyAsync(head, TestContext.Current.CancellationToken));

        var commitDiff = await session.ReadCommitDiffAsync(head, cancellationToken: TestContext.Current.CancellationToken);
        var diffFile = Assert.Single(commitDiff);
        Assert.Equal("tracked.txt", diffFile.NewPath);
        Assert.True(diffFile.IsNewFile);

        var commitChanges = await session.ReadCommitFileChangesAsync(head, TestContext.Current.CancellationToken);
        Assert.Equal("tracked.txt", Assert.Single(commitChanges).Path);

        repo.WriteFile("tracked.txt", "two\n");
        var workingDiff = await session.ReadWorkingDiffAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("tracked.txt", Assert.Single(workingDiff).NewPath);

        var worktrees = await session.ReadWorktreesAsync(TestContext.Current.CancellationToken);
        Assert.True(Assert.Single(worktrees).IsMain);

        var submodules = await session.ReadSubmodulesAsync(TestContext.Current.CancellationToken);
        Assert.Empty(submodules);
    }

    [Fact]
    public async Task OpenAsync_FromSubdirectory_ResolvesTopLevelPath()
    {
        using var repo = new TempRepo();
        repo.WriteFile("nested/dir/file.txt", "content");
        repo.Commit("Nested file");
        var nestedPath = Path.Combine(repo.RepoPath, "nested", "dir");

        var session = await RepoSession.OpenAsync(repo.Runner, nestedPath, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Path.GetFullPath(repo.RepoPath), session.RepoPath);
    }

    [Fact]
    public async Task OpenAsync_WhenPathDoesNotExist_ThrowsDirectoryNotFound()
    {
        using var repo = new TempRepo();
        var missing = Path.Combine(repo.RepoPath, "does-not-exist");

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => RepoSession.OpenAsync(repo.Runner, missing, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RunMutatingAsync_SerializesConcurrentOperations()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base");
        repo.Commit("Base commit");
        repo.WriteFile("a.txt", "a");
        repo.WriteFile("b.txt", "b");
        var log = new MemoryCommandLog();
        var runner = new GitRunner(repo.Runner.ExecutablePath, log);
        var session = await RepoSession.OpenAsync(runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var active = 0;
        var maxActive = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task MutateAsync(string path)
        {
            await session.RunMutatingAsync(async token =>
            {
                var current = Interlocked.Increment(ref active);
                if (current > maxActive)
                {
                    maxActive = current;
                }

                try
                {
                    await new IndexOps(runner).StageAsync(repo.RepoPath, [path], cancellationToken: token);
                    await release.Task.WaitAsync(token);
                }
                finally
                {
                    Interlocked.Decrement(ref active);
                }
            });
        }

        var first = MutateAsync("a.txt");
        var second = MutateAsync("b.txt");

        // A free queue runs the action before the call returns, so only the first one is in.
        Assert.Equal(1, maxActive);
        release.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(1, maxActive);
        var stageEntries = log.Entries
            .Where(entry => entry.Arguments.Contains("add"))
            .ToList();
        Assert.Equal(2, stageEntries.Count);
        Assert.All(stageEntries, entry => Assert.Contains("--pathspec-from-file=-", entry.Arguments));
        var status = await new StatusParser(runner).ReadStatusAsync(repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains(status.Changes, change => change.Path == "a.txt" && change.IsStaged);
        Assert.Contains(status.Changes, change => change.Path == "b.txt" && change.IsStaged);
    }

    [Fact]
    public async Task TryRunMutatingAsync_ReturnsFalseWhileBusy()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Base commit");
        var session = await RepoSession.OpenAsync(repo.Runner, repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = session.RunMutatingAsync(async _ =>
        {
            started.SetResult();
            await release.Task;
        }, TestContext.Current.CancellationToken);

        await started.Task;
        var skipped = await session.TryRunMutatingAsync(_ => Task.CompletedTask, TestContext.Current.CancellationToken);
        release.SetResult();
        await first;
        var ran = await session.TryRunMutatingAsync(_ => Task.CompletedTask, TestContext.Current.CancellationToken);

        Assert.False(skipped);
        Assert.True(ran);
    }
}
