using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class RefParserGitTests
{
    [Fact]
    public async Task ReadRefsAsync_ReturnsUpstreamBranchTagAndDetachedHead()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        repo.Run("config", "remote.origin.url", "https://example.invalid/repo.git");
        repo.Run("config", "remote.origin.fetch", "+refs/heads/*:refs/remotes/origin/*");
        repo.Run("update-ref", "refs/remotes/origin/main", "HEAD");
        repo.Run("branch", "--set-upstream-to=origin/main", "main");
        repo.WriteFile("file.txt", "two");
        repo.Commit("Ahead commit");
        repo.Branch("feature/no-upstream");
        repo.Run("tag", "v1.0");
        repo.Run("tag", "-a", "v2.0", "-m", "Annotated tag");

        var parser = new RefParser(repo.Runner);
        var refs = await parser.ReadRefsAsync(repo.RepoPath);

        var main = Assert.Single(refs, r => r.Kind == RefKind.LocalBranch && r.Name == "main");
        Assert.True(main.IsCurrent);
        Assert.Equal("origin/main", main.Upstream);
        Assert.Equal(1, main.Ahead);
        Assert.Equal(0, main.Behind);

        var feature = Assert.Single(refs, r => r.Kind == RefKind.LocalBranch && r.Name == "feature/no-upstream");
        Assert.Null(feature.Upstream);
        Assert.False(feature.IsCurrent);

        var remote = Assert.Single(refs, r => r.Kind == RefKind.RemoteBranch && r.Name == "origin/main");
        Assert.NotEqual(main.TargetSha, remote.TargetSha);

        var tag = Assert.Single(refs, r => r.Kind == RefKind.Tag && r.Name == "v1.0");
        Assert.Equal(main.TargetSha, tag.TargetSha);
        var annotated = Assert.Single(refs, r => r.Kind == RefKind.Tag && r.Name == "v2.0");
        Assert.Equal(main.TargetSha, annotated.TargetSha);
    }

    [Fact]
    public async Task ReadRefsSnapshotAsync_ReturnsRawOutputAndParsedRefs()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        repo.Branch("topic");
        repo.Run("tag", "v1.0");

        var parser = new RefParser(repo.Runner);
        var snapshot = await parser.ReadRefsSnapshotAsync(repo.RepoPath);

        Assert.Contains("refs/heads/main", snapshot.RawOutput);
        Assert.Contains("refs/heads/topic", snapshot.RawOutput);
        Assert.Contains("refs/tags/v1.0", snapshot.RawOutput);
        Assert.Equal(RefParser.ParseRefs(snapshot.RawOutput), snapshot.Refs);
        Assert.Equal(await parser.ReadRefsAsync(repo.RepoPath), snapshot.Refs);
    }

    [Fact]
    public async Task ReadHeadAsync_DetachedHead_ReportsDetachedWithSha()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        repo.Run("checkout", "--quiet", "--detach", "HEAD");

        var parser = new RefParser(repo.Runner);
        var head = await parser.ReadHeadAsync(repo.RepoPath);

        Assert.True(head.IsDetached);
        Assert.Null(head.Branch);
        Assert.NotNull(head.Sha);
        Assert.Equal(40, head.Sha!.Length);
    }

    [Fact]
    public async Task ReadHeadAsync_AttachedHead_ReportsBranchAndSha()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");

        var parser = new RefParser(repo.Runner);
        var head = await parser.ReadHeadAsync(repo.RepoPath);

        Assert.False(head.IsDetached);
        Assert.Equal("main", head.Branch);
        Assert.NotNull(head.Sha);
    }

    [Fact]
    public async Task ReadHeadAsync_UnbornHead_ReportsBranchWithNoSha()
    {
        using var repo = new TempRepo();
        var parser = new RefParser(repo.Runner);

        var head = await parser.ReadHeadAsync(repo.RepoPath);

        Assert.False(head.IsDetached);
        Assert.Equal("main", head.Branch);
        Assert.Null(head.Sha);
    }

    [Fact]
    public async Task ReadHeadAsync_BranchNamedDetached_IsAnAttachedBranch()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        repo.Run("checkout", "--quiet", "-b", "(detached)");

        var head = await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath);

        Assert.False(head.IsDetached);
        Assert.Equal("(detached)", head.Branch);
        Assert.NotNull(head.Sha);
    }

    [Fact]
    public async Task ReadHeadAsync_UnusualBranchNames_ReportsTheFullName()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        const string branch = "feature/ветка-(detached)";
        repo.Run("checkout", "--quiet", "-b", branch);

        var head = await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath);

        Assert.False(head.IsDetached);
        Assert.Equal(branch, head.Branch);
        Assert.NotNull(head.Sha);
    }

    [Fact]
    public async Task ReadHeadAsync_BranchWithTrailingNonBreakingSpace_IsNotTrimmed()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        var branch = "trail\u00a0";
        repo.Run("checkout", "--quiet", "-b", branch);

        var head = await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath);

        Assert.False(head.IsDetached);
        Assert.Equal(branch, head.Branch);
        Assert.NotNull(head.Sha);
    }

    [Fact]
    public async Task ReadHeadAsync_OutsideRepository_ThrowsGitException()
    {
        using var repo = new TempRepo();
        var path = Directory.CreateTempSubdirectory("woodpile-not-a-repo-").FullName;
        try
        {
            var exception = await Assert.ThrowsAsync<GitException>(
                () => new RefParser(repo.Runner).ReadHeadAsync(path));
            Assert.NotEqual(0, exception.ExitCode);
        }
        finally
        {
            TestDirectory.Delete(path);
        }
    }

    [Fact]
    public async Task ReadHeadAsync_WhenBranchSwitchesAwayAndBack_ResolvesTheSampledRef()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "main");
        repo.Commit("Main one");
        var mainSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("checkout", "--quiet", "-b", "other");
        repo.WriteFile("file.txt", "other");
        repo.Commit("Other one");
        repo.Run("checkout", "--quiet", "main");
        var step = 0;
        var log = new HeadSwitchLog(entry =>
        {
            if (step == 0 && entry.Arguments.Contains("symbolic-ref"))
            {
                step = 1;
                repo.Run("checkout", "--quiet", "other");
            }
            else if (step == 1 && entry.Arguments.Contains("refs/heads/main"))
            {
                step = 2;
                repo.Run("checkout", "--quiet", "main");
            }
        });
        var parser = new RefParser(new GitRunner(repo.Runner.ExecutablePath, log));

        var head = await parser.ReadHeadAsync(repo.RepoPath);

        Assert.Equal(2, Volatile.Read(ref step));
        Assert.False(head.IsDetached);
        Assert.Equal("main", head.Branch);
        Assert.Equal(mainSha, head.Sha);
        Assert.Contains(log.Entries, entry => entry.Arguments.Contains("refs/heads/main"));
        Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains("status"));
    }

    [Fact]
    public async Task ReadHeadAsync_UsesNoStatusCommand()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        var log = new MemoryCommandLog();
        var parser = new RefParser(new Woodpile.Git.Running.GitRunner(repo.Runner.ExecutablePath, log));

        await parser.ReadHeadAsync(repo.RepoPath);

        Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains("status"));
        Assert.Contains(log.Entries, entry => entry.Arguments.Contains("symbolic-ref"));
        Assert.Contains(log.Entries, entry => entry.Arguments.Contains("rev-parse"));
    }

    [Fact]
    public async Task ReadHeadAsync_WhenHeadChangesBetweenReads_ValidatesAndRetries()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "main");
        repo.Commit("Main one");
        repo.Run("checkout", "--quiet", "-b", "other");
        repo.WriteFile("file.txt", "other");
        repo.Commit("Other one");
        var otherSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("checkout", "--quiet", "main");
        var changed = 0;
        var log = new CheckoutAfterFirstBranchRead(repo, () => Interlocked.Exchange(ref changed, 1) == 0);
        var parser = new RefParser(new Woodpile.Git.Running.GitRunner(repo.Runner.ExecutablePath, log));

        var head = await parser.ReadHeadAsync(repo.RepoPath);

        Assert.Equal(1, Volatile.Read(ref changed));
        Assert.False(head.IsDetached);
        Assert.Equal("other", head.Branch);
        Assert.Equal(otherSha, head.Sha);
        Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains("status"));
    }

    private sealed class CheckoutAfterFirstBranchRead(TempRepo repo, Func<bool> shouldCheckout) : ICommandLog
    {
        public List<CommandLogEntry> Entries { get; } = [];

        public void Log(CommandLogEntry entry)
        {
            lock (Entries)
            {
                Entries.Add(entry);
            }

            if (entry.Arguments.Contains("symbolic-ref") && shouldCheckout())
            {
                repo.Run("checkout", "--quiet", "other");
            }
        }
    }

    private sealed class HeadSwitchLog(Action<CommandLogEntry> onLog) : ICommandLog
    {
        public List<CommandLogEntry> Entries { get; } = [];

        public void Log(CommandLogEntry entry)
        {
            lock (Entries)
            {
                Entries.Add(entry);
            }

            onLog(entry);
        }
    }
}
