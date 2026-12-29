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

    [NeedsFact(MachineAbility.SymbolicLink)]
    public async Task ReadHeadAsync_LegacySymlinkHead_ReportsAnAttachedBranch()
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Base");
        var oid = repo.Run("rev-parse", "HEAD").StandardOutput.TrimEnd('\r', '\n');
        ReplaceHeadWithSymlink(repo);

        Assert.Equal("refs/heads/main", repo.Run("symbolic-ref", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
        Assert.Equal(new HeadInfo(false, "main", oid), await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath));
    }

    [NeedsFact(MachineAbility.SymbolicLink)]
    public async Task ReadHeadAsync_DanglingLegacySymlinkHead_ReportsAnUnbornBranch()
    {
        using var repo = new TempRepo();
        ReplaceHeadWithSymlink(repo);

        Assert.Equal("refs/heads/main", repo.Run("symbolic-ref", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
        Assert.Equal(new HeadInfo(false, "main", null), await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath));
    }

    private static void ReplaceHeadWithSymlink(TempRepo repo)
    {
        var headPath = Path.Combine(repo.RepoPath, ".git", "HEAD");
        File.Delete(headPath);
        File.CreateSymbolicLink(headPath, Path.Combine("refs", "heads", "main"));
    }

    [Fact]
    public async Task ReadHeadAsync_UnbornHead_DoesNotResolveATagWithTheFullBranchName()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        repo.Run("tag", "refs/heads/missing");
        repo.Run("symbolic-ref", "HEAD", "refs/heads/missing");

        Assert.Equal(new HeadInfo(false, "missing", null), await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath));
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

    [Theory]
    [InlineData("")]
    [InlineData("\u00a0")]
    [InlineData("\u2003")]
    public async Task ReadHeadAsync_OnlyTrimsTrailingAsciiWhitespace(string branchSuffix)
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        var branch = $"trail{branchSuffix}";
        repo.Run("checkout", "--quiet", "-b", branch);
        repo.WriteFile(".git/HEAD", $"ref: refs/heads/{branch}\t  \t\r\n");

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
        var snapshot = await File.ReadAllTextAsync(Path.Combine(repo.RepoPath, ".git", "HEAD"));
        repo.Run("checkout", "--quiet", "other");
        var log = new HeadSwitchLog(entry =>
        {
            if (entry.Arguments.Contains("refs/heads/main"))
            {
                repo.Run("checkout", "--quiet", "main");
            }
        });
        var parser = new RefParser(new GitRunner(repo.Runner.ExecutablePath, log));

        var head = await parser.ResolveHeadSnapshotAsync(repo.RepoPath, snapshot, default);

        Assert.Equal(new HeadInfo(false, "main", mainSha), head);
        Assert.Contains("refs/heads/main", Assert.Single(log.Entries).Arguments);
        Assert.Equal("main", repo.Run("symbolic-ref", "--short", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
    }

    [Fact]
    public async Task ResolveHeadSnapshotAsync_DetachedSnapshotKeepsItsOidDuringAnAttachDetachCycle()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "first");
        repo.Commit("First");
        var detachedSha = repo.Run("rev-parse", "HEAD").StandardOutput.TrimEnd('\r', '\n');
        repo.WriteFile("file.txt", "second");
        repo.Commit("Second");
        repo.Run("checkout", "--quiet", "--detach", detachedSha);
        var snapshot = await File.ReadAllTextAsync(Path.Combine(repo.RepoPath, ".git", "HEAD"));

        repo.Checkout("main");
        var log = new MemoryCommandLog();
        var parser = new RefParser(new GitRunner(repo.Runner.ExecutablePath, log));
        var head = await parser.ResolveHeadSnapshotAsync(repo.RepoPath, snapshot, default);
        repo.Run("checkout", "--quiet", "--detach", detachedSha);

        Assert.Equal(new HeadInfo(true, null, detachedSha), head);
        Assert.Empty(log.Entries);
    }

    [Fact]
    public async Task ReadHeadAsync_ReadsTheLinkedWorktreesOwnHead()
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Base");
        var detachedSha = repo.Run("rev-parse", "HEAD").StandardOutput.TrimEnd('\r', '\n');
        var worktree = Path.Combine(repo.RepoPath, "linked");
        repo.Run("worktree", "add", "--quiet", "--detach", worktree);
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Main");

        Assert.Equal(new HeadInfo(true, null, detachedSha), await new RefParser(repo.Runner).ReadHeadAsync(worktree));
    }

    [Fact]
    public async Task ReadHeadAsync_AcceptsSha256AndCrLf()
    {
        using var repo = new TempRepo();
        var path = Path.Combine(repo.RepoPath, "sha256");
        repo.Run("init", "--quiet", "-b", "main", "--object-format=sha256", path);
        repo.Run("-C", path, "-c", "user.name=Example", "-c", "user.email=dev@example.com",
            "commit", "--quiet", "--allow-empty", "-m", "Base");
        var oid = repo.Run("-C", path, "rev-parse", "HEAD").StandardOutput.TrimEnd('\r', '\n');
        await File.WriteAllTextAsync(Path.Combine(path, ".git", "HEAD"), oid + "\r\n");

        Assert.Equal(64, oid.Length);
        Assert.Equal(new HeadInfo(true, null, oid), await new RefParser(repo.Runner).ReadHeadAsync(path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ref: refs/heads/bad..name\n")]
    [InlineData("ref: refs/heads/bad\nextra\n")]
    [InlineData("ref: refs/heads/main\rextra\r\n")]
    [InlineData("ref: refs/heads/main\n\n")]
    public async Task ReadHeadAsync_CorruptHead_ThrowsGitException(string contents)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".git/HEAD", contents);

        await Assert.ThrowsAsync<GitException>(() => new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath));
    }

    [NeedsFact(MachineAbility.GitReftable)]
    public async Task ReadHeadAsync_UsesTheReftableHeadInsteadOfThePlaceholder()
    {
        using var repo = new TempRepo();
        var path = Path.Combine(repo.RepoPath, "reftable");
        repo.Run("init", "--quiet", "-b", "main", "--ref-format=reftable", path);
        var parser = new RefParser(repo.Runner);
        Assert.Equal(new HeadInfo(false, "main", null), await parser.ReadHeadAsync(path));

        repo.Run("-C", path, "-c", "user.name=Example", "-c", "user.email=dev@example.com",
            "commit", "--quiet", "--allow-empty", "-m", "Base");
        var oid = repo.Run("-C", path, "rev-parse", "HEAD").StandardOutput.TrimEnd('\r', '\n');
        Assert.Equal(new HeadInfo(false, "main", oid), await parser.ReadHeadAsync(path));

        repo.Run("-C", path, "checkout", "--quiet", "--detach", oid);
        Assert.Equal(new HeadInfo(true, null, oid), await parser.ReadHeadAsync(path));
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

        Assert.Collection(log.Entries,
            entry => Assert.Contains("--absolute-git-dir", entry.Arguments),
            entry => Assert.Contains("refs/heads/main", entry.Arguments));
    }

    [Fact]
    public async Task ReadHeadAsync_WhenHeadChangesAfterFindingTheGitDir_ReadsTheNewHead()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "main");
        repo.Commit("Main one");
        repo.Run("checkout", "--quiet", "-b", "other");
        repo.WriteFile("file.txt", "other");
        repo.Commit("Other one");
        var otherSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("checkout", "--quiet", "main");
        var log = new HeadSwitchLog(entry =>
        {
            if (entry.Arguments.Contains("--absolute-git-dir"))
            {
                repo.Checkout("other");
            }
        });
        var parser = new RefParser(new Woodpile.Git.Running.GitRunner(repo.Runner.ExecutablePath, log));

        var head = await parser.ReadHeadAsync(repo.RepoPath);

        Assert.False(head.IsDetached);
        Assert.Equal("other", head.Branch);
        Assert.Equal(otherSha, head.Sha);
        Assert.DoesNotContain(log.Entries, entry => entry.Arguments.Contains("status"));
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
