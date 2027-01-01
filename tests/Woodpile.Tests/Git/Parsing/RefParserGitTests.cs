using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Platform.Storage;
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
        var refs = await parser.ReadRefsAsync(repo.RepoPath, TestContext.Current.CancellationToken);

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
        var snapshot = await parser.ReadRefsSnapshotAsync(repo.RepoPath, TestContext.Current.CancellationToken);

        Assert.Contains("refs/heads/main", snapshot.RawOutput);
        Assert.Contains("refs/heads/topic", snapshot.RawOutput);
        Assert.Contains("refs/tags/v1.0", snapshot.RawOutput);
        Assert.Equal(RefParser.ParseRefs(snapshot.RawOutput), snapshot.Refs);
        Assert.Equal(await parser.ReadRefsAsync(repo.RepoPath, TestContext.Current.CancellationToken), snapshot.Refs);
    }

    [Fact]
    public async Task ReadHeadAsync_DetachedHead_ReportsDetachedWithSha()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        repo.Run("checkout", "--quiet", "--detach", "HEAD");

        var parser = new RefParser(repo.Runner);
        var head = await parser.ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken);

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
        var head = await parser.ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken);

        Assert.False(head.IsDetached);
        Assert.Equal("main", head.Branch);
        Assert.NotNull(head.Sha);
    }

    [Fact]
    public async Task ReadHeadAsync_UnbornHead_ReportsBranchWithNoSha()
    {
        using var repo = new TempRepo();
        var parser = new RefParser(repo.Runner);

        var head = await parser.ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken);

        Assert.False(head.IsDetached);
        Assert.Equal("main", head.Branch);
        Assert.Null(head.Sha);
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData("main")]
    [InlineData("main\u00a0")]
    public async Task ReadHeadAsync_LegacySymlinkHead_ReportsItsLiteralBranch(string branch)
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Base");
        if (branch != "main")
        {
            repo.Branch(branch);
        }

        var oid = repo.Run("rev-parse", "HEAD").StandardOutput.TrimEnd('\r', '\n');
        ReplaceHeadWithSymlink(Path.Combine(repo.RepoPath, ".git", "HEAD"), $"refs/heads/{branch}");

        Assert.Equal($"refs/heads/{branch}", repo.Run("symbolic-ref", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
        Assert.Equal(oid, repo.Run("rev-parse", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
        Assert.Empty(repo.Run("status", "--short").StandardOutput);
        Assert.Equal(new HeadInfo(false, branch, oid), await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath));
    }

    [NeedsFact(MachineAbility.SymbolicLink)]
    public async Task ReadHeadAsync_DanglingLegacySymlinkHead_ReportsAnUnbornBranch()
    {
        using var repo = new TempRepo();
        ReplaceHeadWithSymlink(Path.Combine(repo.RepoPath, ".git", "HEAD"), "refs/heads/main");

        Assert.Equal("refs/heads/main", repo.Run("symbolic-ref", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
        Assert.Equal(new HeadInfo(false, "main", null), await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath));
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData("refs/heads/main ")]
    [InlineData("refs/heads/main\t")]
    [InlineData("refs/heads/main\n")]
    [InlineData("refs/heads/../heads/main")]
    public async Task ReadHeadAsync_LegacySymlinkWithInvalidTarget_IsRejectedAsSymbolicHead(string target)
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Base");
        ReplaceHeadWithSymlink(Path.Combine(repo.RepoPath, ".git", "HEAD"), target);

        Assert.Throws<GitException>(() => repo.Run("symbolic-ref", "HEAD"));
        if (!OperatingSystem.IsWindows() && target.Contains("/../", StringComparison.Ordinal))
        {
            Assert.Equal(repo.Run("rev-parse", "--verify", "refs/heads/main").StandardOutput,
                repo.Run("rev-parse", "--verify", "HEAD").StandardOutput);
        }
        else
        {
            Assert.Throws<GitException>(() => repo.Run("rev-parse", "HEAD"));
        }

        Assert.Empty(repo.Run("status", "--short").StandardOutput);
        await Assert.ThrowsAsync<GitException>(() => new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath));
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadHeadAsync_WhenRegularHeadIsReplacedBeforeOpen_RetriesAsASymlink(bool populated)
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Base");
        var oid = repo.Run("rev-parse", "HEAD").StandardOutput.TrimEnd('\r', '\n');
        repo.Run("checkout", "--quiet", "--detach", oid);
        var branch = populated ? "main" : "missing";
        var fileReads = 0;
        var parser = new RefParser(repo.Runner);

        var head = await parser.ReadHeadAsync(repo.RepoPath, (headPath, token) =>
        {
            Assert.Equal(1, ++fileReads);
            ReplaceHeadWithSymlink(headPath, $"refs/heads/{branch}");
            return RegularFile.ReadAsync(headPath, token);
        }, default);

        Assert.Equal(1, fileReads);
        Assert.Equal(new HeadInfo(false, branch, populated ? oid : null), head);
    }

    [NeedsFact(MachineAbility.SymbolicLink)]
    public async Task ReadHeadAsync_RegularToLinkToRegular_DoesNotReadTheLinkAsADetachedSha()
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Original detached tip");
        var detached = repo.Run("rev-parse", "HEAD").StandardOutput.TrimEnd('\r', '\n');
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Branch tip");
        repo.Run("checkout", "--quiet", "--detach", detached);
        var reads = 0;
        var parser = new RefParser(repo.Runner);

        var head = await parser.ReadHeadAsync(repo.RepoPath, async (path, token) =>
        {
            if (++reads != 1)
            {
                return await RegularFile.ReadAsync(path, token);
            }

            var regularHead = await File.ReadAllTextAsync(path, token);
            ReplaceHeadWithSymlink(path, "refs/heads/main");
            try
            {
                Assert.Equal("refs/heads/main", repo.Run("symbolic-ref", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
                return await RegularFile.ReadAsync(path, token);
            }
            finally
            {
                File.Delete(path);
                await File.WriteAllTextAsync(path, regularHead, token);
            }
        }, default);

        Assert.Equal(2, reads);
        Assert.Equal(detached, repo.Run("rev-parse", "--verify", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
        Assert.Equal(new HeadInfo(true, null, detached), head);
    }

    private static void ReplaceHeadWithSymlink(string headPath, string target)
    {
        File.Delete(headPath);
        File.CreateSymbolicLink(headPath, target);
    }

    [Fact]
    public async Task ReadHeadAsync_SymbolicChain_UsesTheTerminalBranchAndItsUpstream()
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Base");
        var oid = repo.Run("rev-parse", "HEAD").StandardOutput.TrimEnd('\r', '\n');
        repo.Run("config", "remote.origin.url", "https://example.com/repo.git");
        repo.Run("config", "remote.origin.fetch", "+refs/heads/*:refs/remotes/origin/*");
        repo.Run("update-ref", "refs/remotes/origin/main", oid);
        repo.Run("update-ref", "refs/remotes/origin/alias", oid);
        repo.Run("branch", "--set-upstream-to=origin/main", "main");
        repo.Run("symbolic-ref", "refs/heads/second", "refs/heads/main");
        repo.Run("symbolic-ref", "refs/heads/alias", "refs/heads/second");
        repo.Run("config", "branch.alias.remote", "origin");
        repo.Run("config", "branch.alias.merge", "refs/heads/alias");
        repo.Run("symbolic-ref", "HEAD", "refs/heads/alias");
        var parser = new RefParser(repo.Runner);

        var head = await parser.ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        var refs = await parser.ReadRefsAsync(repo.RepoPath, TestContext.Current.CancellationToken);

        Assert.Equal("refs/heads/main", repo.Run("symbolic-ref", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
        Assert.Equal(new HeadInfo(false, "main", oid), head);
        Assert.Equal("main", Assert.Single(refs, reference => reference.IsCurrent).Name);
        Assert.Equal(["HEAD", "refs/remotes/origin/main"], HistoryScope.ForCurrentBranch(refs, head).Revisions);
    }

    [Fact]
    public async Task ReadHeadAsync_SymbolicChainToAnUnbornBranch_DoesNotResolveAConflictingTag()
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Base");
        repo.Run("tag", "refs/heads/missing");
        repo.Run("symbolic-ref", "refs/heads/second", "refs/heads/missing");
        repo.Run("symbolic-ref", "refs/heads/alias", "refs/heads/second");
        repo.Run("symbolic-ref", "HEAD", "refs/heads/alias");

        Assert.Equal("refs/heads/missing", repo.Run("symbolic-ref", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
        Assert.Equal(new HeadInfo(false, "missing", null), await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReadHeadAsync_SymbolicRefCycle_ThrowsGitException()
    {
        using var repo = new TempRepo();
        repo.Run("symbolic-ref", "refs/heads/first", "refs/heads/second");
        repo.Run("symbolic-ref", "refs/heads/second", "refs/heads/first");
        repo.Run("symbolic-ref", "HEAD", "refs/heads/first");

        await Assert.ThrowsAsync<GitException>(() => new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(3, true, false)]
    [InlineData(4, false, false)]
    [InlineData(3, true, true)]
    [InlineData(4, false, true)]
    public async Task ReadHeadAsync_SymbolicDepthMatchesGitIncludingHead(int aliases, bool resolves, bool legacyGit)
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Base");
        var oid = repo.Run("rev-parse", "HEAD").StandardOutput.TrimEnd('\r', '\n');
        var reference = "refs/heads/main";
        for (var index = 1; index <= aliases; index++)
        {
            var alias = $"refs/heads/r{index}";
            repo.Run("symbolic-ref", alias, reference);
            reference = alias;
        }

        repo.Run("symbolic-ref", "HEAD", reference);
        var runner = legacyGit ? new GitRunner(repo.Runner.ExecutablePath, version: new GitVersion(2, 32, 0)) : repo.Runner;
        var parser = new RefParser(runner);
        if (resolves)
        {
            Assert.Equal(oid, repo.Run("rev-parse", "--verify", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
            Assert.Equal(new HeadInfo(false, "main", oid), await parser.ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        }
        else
        {
            Assert.Equal("refs/heads/main", repo.Run("symbolic-ref", reference).StandardOutput.TrimEnd('\r', '\n'));
            Assert.Throws<GitException>(() => repo.Run("rev-parse", "--verify", "HEAD"));
            await Assert.ThrowsAsync<GitException>(() => parser.ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken));
        }
    }

    [Theory]
    [InlineData("HEAD")]
    [InlineData("main-worktree/HEAD")]
    public async Task ResolveHeadSnapshotAsync_RefBackToHead_DoesNotConsultTheLiveHead(string liveHeadRef)
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Base");
        repo.Run("symbolic-ref", "refs/heads/back", liveHeadRef);
        repo.Run("symbolic-ref", "HEAD", "refs/heads/back");
        Assert.Throws<GitException>(() => repo.Run("symbolic-ref", "HEAD"));
        var snapshot = await File.ReadAllTextAsync(Path.Combine(repo.RepoPath, ".git", "HEAD"), TestContext.Current.CancellationToken);
        repo.Run("symbolic-ref", "HEAD", "refs/heads/main");

        await Assert.ThrowsAsync<GitException>(() =>
            new RefParser(repo.Runner).ResolveHeadSnapshotAsync(repo.RepoPath, snapshot, 40, TestContext.Current.CancellationToken));
    }

    [NeedsFact(MachineAbility.LockFile)]
    public async Task ReadHeadAsync_WindowsLooseRefCaseVariant_MatchesGit()
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Base");
        var oid = repo.Run("rev-parse", "HEAD").StandardOutput.TrimEnd('\r', '\n');
        repo.Branch("loose");
        repo.Run("symbolic-ref", "HEAD", "refs/heads/LOOSE");

        Assert.Equal(oid, repo.Run("rev-parse", "--verify", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
        Assert.Equal(new HeadInfo(false, "LOOSE", oid), await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadHeadAsync_SymbolicChainToOrigHead_UsesItsOid(bool legacyGit)
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Base");
        var oid = repo.Run("rev-parse", "HEAD").StandardOutput.TrimEnd('\r', '\n');
        repo.Run("update-ref", "ORIG_HEAD", oid);
        repo.Run("symbolic-ref", "refs/heads/alias", "ORIG_HEAD");
        repo.Run("symbolic-ref", "HEAD", "refs/heads/alias");
        var runner = legacyGit ? new GitRunner(repo.Runner.ExecutablePath, version: new GitVersion(2, 43, 0)) : repo.Runner;

        Assert.Equal("ORIG_HEAD", repo.Run("symbolic-ref", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
        Assert.Equal(oid, repo.Run("rev-parse", "--verify", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
        Assert.Equal(new HeadInfo(false, "ORIG_HEAD", oid), await new RefParser(runner).ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee")]
    public async Task ReadHeadAsync_BrokenTerminalRef_IsNotReportedAsUnborn(string contents)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".git/refs/heads/broken", contents + "\n");
        repo.Run("symbolic-ref", "HEAD", "refs/heads/broken");

        Assert.Throws<GitException>(() => repo.Run("show-ref", "--verify", "--hash", "--", "refs/heads/broken"));
        await Assert.ThrowsAsync<GitException>(() => new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReadHeadAsync_UnbornHead_DoesNotResolveATagWithTheFullBranchName()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        repo.Run("tag", "refs/heads/missing");
        repo.Run("symbolic-ref", "HEAD", "refs/heads/missing");

        Assert.Equal(new HeadInfo(false, "missing", null), await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReadHeadAsync_BranchNamedDetached_IsAnAttachedBranch()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "one");
        repo.Commit("Base commit");
        repo.Run("checkout", "--quiet", "-b", "(detached)");

        var head = await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken);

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

        var head = await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken);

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

        var head = await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken);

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
                () => new RefParser(repo.Runner).ReadHeadAsync(path, TestContext.Current.CancellationToken));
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
        var snapshot = await File.ReadAllTextAsync(Path.Combine(repo.RepoPath, ".git", "HEAD"), TestContext.Current.CancellationToken);
        repo.Run("checkout", "--quiet", "other");
        var log = new HeadSwitchLog(entry =>
        {
            if (entry.Arguments.Contains("show-ref") && entry.Arguments.Contains("refs/heads/main"))
            {
                repo.Run("checkout", "--quiet", "main");
            }
        });
        var parser = new RefParser(new GitRunner(repo.Runner.ExecutablePath, log));

        var head = await parser.ResolveHeadSnapshotAsync(repo.RepoPath, snapshot, 40, TestContext.Current.CancellationToken);

        Assert.Equal(new HeadInfo(false, "main", mainSha), head);
        Assert.Collection(log.Entries,
            entry => Assert.Contains("refs/heads/main", entry.Arguments),
            entry => Assert.Contains("refs/heads/main", entry.Arguments));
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
        var snapshot = await File.ReadAllTextAsync(Path.Combine(repo.RepoPath, ".git", "HEAD"), TestContext.Current.CancellationToken);

        repo.Checkout("main");
        var log = new MemoryCommandLog();
        var parser = new RefParser(new GitRunner(repo.Runner.ExecutablePath, log));
        var head = await parser.ResolveHeadSnapshotAsync(repo.RepoPath, snapshot, 40, TestContext.Current.CancellationToken);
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

        Assert.Equal(new HeadInfo(true, null, detachedSha), await new RefParser(repo.Runner).ReadHeadAsync(worktree, TestContext.Current.CancellationToken));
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
        await File.WriteAllTextAsync(Path.Combine(path, ".git", "HEAD"), oid + "\r\n", TestContext.Current.CancellationToken);

        Assert.Equal(64, oid.Length);
        Assert.Equal(new HeadInfo(true, null, oid), await new RefParser(repo.Runner).ReadHeadAsync(path, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("sha1", 40, 64)]
    [InlineData("sha256", 64, 40)]
    public async Task ReadHeadAsync_RejectsDetachedOidsFromAnotherObjectFormat(string format, int width, int wrongWidth)
    {
        using var repo = new TempRepo();
        var path = Path.Combine(repo.RepoPath, format);
        repo.Run("init", "--quiet", "-b", "main", $"--object-format={format}", path);
        var headFile = Path.Combine(path, ".git", "HEAD");
        var parser = new RefParser(repo.Runner);
        var wrongOid = new string('a', wrongWidth);
        await File.WriteAllTextAsync(headFile, wrongOid + "\n", TestContext.Current.CancellationToken);

        Assert.Throws<GitException>(() => repo.Run("-C", path, "rev-parse", "--verify", "HEAD"));
        await Assert.ThrowsAsync<GitException>(() => parser.ReadHeadAsync(path, TestContext.Current.CancellationToken));

        var oid = new string('b', width);
        await File.WriteAllTextAsync(headFile, oid + "\n\n", TestContext.Current.CancellationToken);
        Assert.Equal(oid, repo.Run("-C", path, "rev-parse", "--verify", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
        Assert.Equal(new HeadInfo(true, null, oid), await parser.ReadHeadAsync(path, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("\n\n")]
    [InlineData(" \t\r\n\r\n")]
    [InlineData("\n\t \n")]
    public async Task ReadHeadAsync_SymbolicHeadWithTrailingWhitespace_MatchesGit(string suffix)
    {
        using var repo = new TempRepo();
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Base");
        var oid = repo.Run("rev-parse", "--verify", "HEAD").StandardOutput.TrimEnd('\r', '\n');
        repo.WriteFile(".git/HEAD", "ref: refs/heads/main" + suffix);

        Assert.Equal("refs/heads/main", repo.Run("symbolic-ref", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
        Assert.Equal(oid, repo.Run("rev-parse", "--verify", "HEAD").StandardOutput.TrimEnd('\r', '\n'));
        Assert.Equal(new HeadInfo(false, "main", oid), await new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ref: refs/heads/bad..name\n")]
    [InlineData("ref: refs/heads/bad\nextra\n")]
    [InlineData("ref: refs/heads/main\rextra\r\n")]
    [InlineData("ref: refs/heads/main\v\f\n")]
    public async Task ReadHeadAsync_CorruptHead_ThrowsGitException(string contents)
    {
        using var repo = new TempRepo();
        repo.WriteFile(".git/HEAD", contents);

        await Assert.ThrowsAsync<GitException>(() => new RefParser(repo.Runner).ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken));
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

        await parser.ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken);

        Assert.Collection(log.Entries,
            entry => Assert.Contains("--absolute-git-dir", entry.Arguments),
            entry => Assert.Contains("symbolic-ref", entry.Arguments),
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

        var head = await parser.ReadHeadAsync(repo.RepoPath, TestContext.Current.CancellationToken);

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
