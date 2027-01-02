using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Platform.Logging;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class UpdateAllOpsGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly TempRepo _other = new();
    private readonly string _remotePath = RemoteTestHelpers.CreateBareRemote();
    private readonly string _worktrees = Directory.CreateTempSubdirectory("woodpile-update-all-").FullName;
    private readonly UpdateAllOps _ops;

    public UpdateAllOpsGitTests()
    {
        RemoteTestHelpers.SeedRemote(_repo, _other, _remotePath);
        _ops = new UpdateAllOps(_repo.Runner);
    }

    public void Dispose()
    {
        // No branch switch in any test.
        Assert.Equal("refs/heads/main", _repo.Run("symbolic-ref", "HEAD").StandardOutput.Trim());
        TestDirectory.Delete(_worktrees);
        _repo.Dispose();
        _other.Dispose();
        RemoteTestHelpers.DeleteDirectory(_remotePath);
    }

    [Fact]
    public async Task BranchThatIsNotCheckedOut_FastForwards()
    {
        AddTrackingBranch("topic");
        var target = PushCommit("topic", "topic.txt");

        var result = Of("topic", await UpdateAsync());

        Assert.Equal((BranchUpdateKind.FastForward, BranchUpdateOutcome.Updated), (result.Step.Kind, result.Outcome));
        Assert.Equal(target, Sha("topic"));
        Assert.Contains("woodpile: update all, move to origin/topic", _repo.Run("reflog", "show", "topic").StandardOutput);
        Assert.False(File.Exists(PathOf("topic.txt")));
        Assert.Empty(Backups());
    }

    [Fact]
    public async Task CurrentBranchWithACleanTree_FastForwardsWithItsFiles()
    {
        var target = PushCommit("main", "new.txt");
        _repo.WriteFile("mine.txt", "not in the way");

        var result = Of("main", await UpdateAsync());

        Assert.Equal((true, BranchUpdateOutcome.Updated, false), (result.Step.IsCurrent, result.Outcome, result.NeedsAttention));
        Assert.Equal(target, Sha("main"));
        Assert.Equal("new.txt", File.ReadAllText(PathOf("new.txt")));
        Assert.Equal("not in the way", File.ReadAllText(PathOf("mine.txt")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CurrentBranchWithEdits_IsSkipped(bool staged)
    {
        PushCommit("main", "new.txt");
        _repo.WriteFile("file.txt", "edited");
        if (staged)
        {
            _repo.Run("add", "file.txt");
        }

        await AssertCurrentIsSkippedAsync("working tree is not clean");

        Assert.Equal("edited", File.ReadAllText(PathOf("file.txt")));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FileOutsideGitInTheWay_KeepsTheCurrentBranch(bool ignored, bool rebased)
    {
        if (rebased)
        {
            RebaseUpstream("main", "new.txt");
        }
        else
        {
            PushCommit("main", "new.txt");
        }

        _repo.WriteFile("new.txt", "mine");
        if (ignored)
        {
            File.AppendAllText(PathOf(".git/info/exclude"), "new.txt\n");
        }

        await AssertCurrentIsSkippedAsync("the update would overwrite new.txt, not in git");

        Assert.Equal("mine", File.ReadAllText(PathOf("new.txt")));
        Assert.Empty(Backups());
    }

    [Theory]
    [InlineData("--assume-unchanged")]
    [InlineData("--skip-worktree")]
    public async Task HiddenEditInTheWay_KeepsTheCurrentBranch(string flag)
    {
        PushCommit("main", "file.txt");
        _repo.Run("update-index", flag, "file.txt");
        _repo.WriteFile("file.txt", "hidden edit");

        await AssertCurrentIsSkippedAsync("git does not show changes in file.txt (assume-unchanged or skip-worktree)");

        Assert.Equal("hidden edit", File.ReadAllText(PathOf("file.txt")));
    }

    // "git reset --hard" also writes over a marked file that the new upstream does not change.
    [Fact]
    public async Task RebasedUpstream_WithAHiddenEditElsewhere_KeepsTheCurrentBranch()
    {
        RebaseUpstream("main", "new.txt");
        _repo.Run("update-index", "--assume-unchanged", "file.txt");
        _repo.WriteFile("file.txt", "hidden edit");

        var result = await AssertCurrentIsSkippedAsync(reason: null);

        Assert.Contains("file.txt", result.Reason, StringComparison.Ordinal);
        Assert.Contains("git update-index --no-assume-unchanged", result.Reason, StringComparison.Ordinal);
        Assert.Equal("hidden edit", File.ReadAllText(PathOf("file.txt")));
    }

    [Fact]
    public async Task UnfinishedMerge_KeepsTheCurrentBranch()
    {
        PushCommit("main", "new.txt");
        File.WriteAllText(PathOf(".git/MERGE_HEAD"), Sha("main") + "\n");

        await AssertCurrentIsSkippedAsync("a merge, rebase, cherry-pick or revert is not finished");
    }

    [Fact]
    public async Task BranchInAnotherWorktree_IsSkippedAndItsFilesStay()
    {
        AddTrackingBranch("topic");
        var before = Sha("topic");
        var folder = Path.Combine(_worktrees, "topic");
        _repo.Run("worktree", "add", "--quiet", folder, "topic");
        PushCommit("topic", "topic.txt");

        var result = Of("topic", await UpdateAsync());

        Assert.Equal((BranchUpdateOutcome.Skipped, false), (result.Outcome, result.NeedsAttention));
        Assert.StartsWith("checked out in worktree ", result.Reason);
        Assert.Equal(before, Sha("topic"));
        Assert.False(File.Exists(Path.Combine(folder, "topic.txt")));
        Assert.Empty(_repo.Run("-C", folder, "status", "--porcelain").StandardOutput);
    }

    [Fact]
    public async Task CommandInAWorktree_UpdatesItsBranchAndSkipsTheMainFolder()
    {
        AddTrackingBranch("topic");
        var folder = Path.Combine(_worktrees, "topic");
        _repo.Run("worktree", "add", "--quiet", folder, "topic");
        var main = Sha("main");
        PushCommit("main", "new.txt");
        PushCommit("topic", "topic.txt");

        var results = await UpdateAsync(folder);

        Assert.Equal((true, BranchUpdateOutcome.Updated), (Of("topic", results).Step.IsCurrent, Of("topic", results).Outcome));
        Assert.True(File.Exists(Path.Combine(folder, "topic.txt")));
        Assert.Equal(BranchUpdateOutcome.Skipped, Of("main", results).Outcome);
        Assert.Equal(main, Sha("main"));
        Assert.False(File.Exists(PathOf("new.txt")));
    }

    [Fact]
    public async Task CurrentBranchThatIsAlsoInAnotherWorktree_IsSkipped()
    {
        _repo.Run("worktree", "add", "--quiet", "--force", Path.Combine(_worktrees, "copy"), "main");
        PushCommit("main", "new.txt");

        var result = await AssertCurrentIsSkippedAsync(reason: null);

        Assert.StartsWith("checked out in worktree ", result.Reason);
    }

    [Theory]
    [InlineData("rebase-merge/head-name", "refs/heads/topic\n")]
    [InlineData("rebase-merge/update-refs", "refs/heads/topic\n1111\n2222\n")]
    [InlineData("BISECT_START", "topic\n")]
    public async Task BranchOfARebaseOrBisectInAWorktree_IsSkipped(string file, string content)
    {
        AddTrackingBranch("topic");
        var before = Sha("topic");
        _repo.Run("worktree", "add", "--quiet", "--detach", Path.Combine(_worktrees, "busy"), "topic");
        var state = PathOf($".git/worktrees/busy/{file}");
        Directory.CreateDirectory(Path.GetDirectoryName(state)!);
        File.WriteAllText(state, content);
        PushCommit("topic", "topic.txt");

        var result = Of("topic", await UpdateAsync());

        Assert.Equal((BranchUpdateOutcome.Skipped, "a rebase or a bisect uses the branch"), (result.Outcome, result.Reason));
        Assert.Equal(before, Sha("topic"));
    }

    [Fact]
    public async Task RebasedUpstream_MovesTheCurrentBranchAndKeepsABackup()
    {
        var before = RebaseUpstream("main", "new.txt");
        var target = RemoteSha("main");

        var plan = await PlanAsync();
        Assert.Equal((BranchUpdateKind.UpstreamRebased, true), (plan.Single().Kind, plan.Single().NeedsConfirmation));
        Assert.Equal(before, Sha("main"));
        Assert.Empty(Backups());

        var result = Of("main", await _ops.RunAsync(_repo.RepoPath, plan, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(BranchUpdateOutcome.Rebased, result.Outcome);
        Assert.Equal(target, Sha("main"));
        Assert.True(File.Exists(PathOf("new.txt")));
        var backup = Assert.Single(Backups());
        Assert.Equal((before, "main", BackupKind.Head), (backup.Sha, backup.Branch, backup.Kind));

        await new RewriteOps(_repo.Runner).UndoBackupAsync(_repo.RepoPath, backup.RefName, stashLocalChanges: false, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(before, Sha("main"));
    }

    [Fact]
    public async Task RebasedUpstream_MovesABranchThatIsNotCheckedOutAndKeepsABackup()
    {
        AddTrackingBranch("topic");
        var before = RebaseUpstream("topic", "topic.txt");

        var plan = await PlanAsync();
        Assert.True(plan.Single(step => step.Branch == "topic").NeedsConfirmation);
        var result = Of("topic", await _ops.RunAsync(_repo.RepoPath, plan, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(BranchUpdateOutcome.Rebased, result.Outcome);
        Assert.Equal(RemoteSha("topic"), Sha("topic"));
        var backup = Assert.Single(Backups());
        Assert.Equal((before, "topic"), (backup.Sha, backup.Branch));
        Assert.False(File.Exists(PathOf("topic.txt")));
    }

    [Fact]
    public async Task OwnCommit_KeepsTheBranch()
    {
        PushCommit("main", "new.txt");
        _repo.WriteFile("own.txt", "own");
        _repo.Commit("Own");
        var before = Sha("main");

        var result = Of("main", await UpdateAsync());

        Assert.Equal((BranchUpdateKind.Diverged, 1), (result.Step.Kind, result.Step.OwnCommits));
        Assert.Equal((BranchUpdateOutcome.Skipped, true), (result.Outcome, result.NeedsAttention));
        Assert.Equal(before, Sha("main"));
    }

    [Fact]
    public async Task OwnMergeCommit_CountsAsAnOwnCommit()
    {
        // "git cherry" does not list the merge, and every other commit has a copy in the upstream.
        RebaseUpstream("main", "new.txt");
        var merge = _repo.Run("commit-tree", "HEAD^{tree}", "-p", "HEAD", "-p", "HEAD^", "-m", "Merge").StandardOutput.Trim();
        _repo.Run("reset", "--quiet", "--hard", merge);

        var result = Of("main", await UpdateAsync());

        Assert.Equal((BranchUpdateKind.Diverged, 1), (result.Step.Kind, result.Step.OwnCommits));
        Assert.Equal(merge, Sha("main"));
    }

    [Fact]
    public async Task BranchesWithNothingToDo_StayAndAreNamedByKind()
    {
        _repo.Run("branch", "--no-track", "local");
        AddTrackingBranch("gone");
        _other.Run("push", "--quiet", "origin", "--delete", "gone");
        AddTrackingBranch("same");
        _repo.WriteFile("ahead.txt", "ahead");
        _repo.Commit("Ahead");
        var before = _repo.Run("for-each-ref", "refs/heads").StandardOutput;

        var results = await UpdateAsync();

        Assert.Equal(
            [("gone", BranchUpdateKind.UpstreamGone), ("local", BranchUpdateKind.NoUpstream), ("main", BranchUpdateKind.Ahead), ("same", BranchUpdateKind.UpToDate)],
            results.Select(result => (result.Step.Branch, result.Step.Kind)));
        Assert.DoesNotContain(results, result => result.NeedsAttention);
        Assert.Equal(before, _repo.Run("for-each-ref", "refs/heads").StandardOutput);
    }

    [Fact]
    public async Task SymbolicBranch_IsLeftToTheBranchThatItNames()
    {
        PushCommit("main", "new.txt");
        _repo.Run("symbolic-ref", "refs/heads/alias", "refs/heads/main");
        _repo.Run("config", "branch.alias.remote", "origin");
        _repo.Run("config", "branch.alias.merge", "refs/heads/main");

        Assert.Equal("main", Assert.Single(await UpdateAsync()).Step.Branch);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BranchThatChangedAfterThePlan_FailsAndTheOthersMove(bool rebased)
    {
        AddTrackingBranch("a");
        AddTrackingBranch("b");
        if (rebased)
        {
            RebaseUpstream("a", "a.txt");
        }
        else
        {
            PushCommit("a", "a.txt");
        }

        var target = PushCommit("b", "b.txt");
        var plan = await PlanAsync();
        var late = _repo.Run("commit-tree", "a^{tree}", "-p", "a", "-m", "Late").StandardOutput.Trim();
        _repo.Run("update-ref", "refs/heads/a", late);

        var results = await _ops.RunAsync(_repo.RepoPath, plan, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal((BranchUpdateOutcome.Failed, "the branch changed after the check"), (Of("a", results).Outcome, Of("a", results).Reason));
        Assert.Equal(late, Sha("a"));
        Assert.Equal(BranchUpdateOutcome.Updated, Of("b", results).Outcome);
        Assert.Equal(target, Sha("b"));
        Assert.Empty(Backups());
    }

    [Fact]
    public async Task EditOrCheckoutAfterThePlan_StopsTheMove()
    {
        AddTrackingBranch("topic");
        var before = RebaseUpstream("main", "new.txt");
        var topic = Sha("topic");
        PushCommit("topic", "topic.txt");
        var plan = await PlanAsync();
        _ops.BeforeCheckForTests = step =>
        {
            if (step.Branch == "main")
            {
                _repo.WriteFile("file.txt", "late edit");
            }
            else
            {
                _repo.Run("worktree", "add", "--quiet", Path.Combine(_worktrees, "late"), "topic");
            }
        };

        var results = await _ops.RunAsync(_repo.RepoPath, plan, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("working tree is not clean", Of("main", results).Reason);
        Assert.Equal(before, Sha("main"));
        Assert.Equal("late edit", File.ReadAllText(PathOf("file.txt")));
        Assert.StartsWith("checked out in worktree ", Of("topic", results).Reason);
        Assert.Equal(topic, Sha("topic"));
        Assert.Empty(Backups());
    }

    [Fact]
    public async Task GitError_IsTheReasonAndTheOthersMove()
    {
        AddTrackingBranch("a");
        AddTrackingBranch("b");
        PushCommit("a", "a.txt");
        var target = PushCommit("b", "b.txt");
        var plan = await PlanAsync();
        File.WriteAllText(PathOf(".git/refs/heads/a.lock"), string.Empty);

        var results = await _ops.RunAsync(_repo.RepoPath, plan, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(BranchUpdateOutcome.Failed, Of("a", results).Outcome);
        Assert.Contains("a.lock", Of("a", results).Reason);
        Assert.Equal(target, Sha("b"));
    }

    [Fact]
    public async Task MovedTag_DoesNotStopTheFetch()
    {
        _repo.Run("tag", "v1");
        _repo.Run("push", "--quiet", "origin", "v1");
        var target = PushCommit("main", "new.txt");
        _other.Run("tag", "--force", "v1");
        _other.Run("push", "--quiet", "--force", "origin", "v1");

        await UpdateAsync();

        Assert.Equal(target, Sha("v1"));
    }

    [Theory]
    [InlineData("+refs/*:refs/*")]
    [InlineData("refs/heads/*:refs/heads/*")]
    [InlineData("main:copy")]
    public async Task FetchThatWritesLocalBranches_IsRefused(string refspec)
    {
        _repo.Run("branch", "--no-track", "only-here");
        _repo.Run("config", "--add", "remote.origin.fetch", refspec);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _ops.FetchAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains(refspec, error.Message);
        Assert.Equal(Sha("main"), Sha("only-here"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FastForward_FileInPlaceOfASubmodule_UpdatesOnlyACleanOne(bool edited)
    {
        const string path = SubmoduleTestHelpers.SubmodulePath;
        using var child = SubmoduleTestHelpers.CreateChild();
        AddSubmodule(child);
        ReplaceSubmoduleWithAFile();
        if (edited)
        {
            _repo.WriteFile($"{path}/mine.txt", "only here");
        }

        var result = Of("main", await UpdateAsync());

        Assert.Equal(edited ? BranchUpdateOutcome.Skipped : BranchUpdateOutcome.Updated, result.Outcome);
        Assert.Equal(edited, File.Exists(PathOf($"{path}/mine.txt")));
        Assert.Equal(!edited, File.Exists(PathOf(path)));
        Assert.True(Directory.Exists(PathOf($".git/modules/{path}")));
    }

    [Fact]
    public async Task UpstreamRebased_FileInPlaceOfACleanSubmodule_Skips()
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        AddSubmodule(child);
        RebaseUpstream("main", "new.txt");
        _repo.Run("submodule", "--quiet", "update", "--init");
        ReplaceSubmoduleWithAFile();

        var result = Of("main", await UpdateAsync());

        Assert.Equal((BranchUpdateKind.UpstreamRebased, BranchUpdateOutcome.Skipped), (result.Step.Kind, result.Outcome));
        Assert.True(Directory.Exists(PathOf(SubmoduleTestHelpers.SubmodulePath)));
    }

    private void ReplaceSubmoduleWithAFile()
    {
        _other.Run("fetch", "--quiet", "origin");
        _other.Run("checkout", "--quiet", "main");
        _other.Run("reset", "--quiet", "--hard", "origin/main");
        _other.Run("rm", "--quiet", "-r", SubmoduleTestHelpers.SubmodulePath);
        _other.WriteFile(SubmoduleTestHelpers.SubmodulePath, "now a file");
        _other.Commit("Replace the submodule with a file");
        _other.Run("push", "--quiet", "origin", "main");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Submodule_MovesUnlessACommitWouldBeLost(bool hasLocalCommit)
    {
        const string path = SubmoduleTestHelpers.SubmodulePath;
        using var child = SubmoduleTestHelpers.CreateChild();
        _other.Run("submodule", "--quiet", "add", child.RepoPath, path);
        _other.Commit("Add submodule");
        _other.Run("push", "--quiet", "origin", "main");
        _repo.Run("pull", "--quiet", "--ff-only");
        _repo.Run("submodule", "--quiet", "update", "--init");
        _repo.Run("config", "submodule.recurse", "true");
        var next = SubmoduleTestHelpers.MoveSubmoduleToNewCommit(_other, child);
        _other.Commit("Move submodule");
        _other.Run("push", "--quiet", "origin", "main");
        var plan = await PlanAsync();
        string Head() => _repo.Run("-C", path, "rev-parse", "HEAD").StandardOutput.Trim();
        var head = Head();
        if (hasLocalCommit)
        {
            _ops.BeforeSubmodulesForTests = () =>
            {
                _repo.Run("-C", path, "-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "--allow-empty", "-m", "Only here");
                head = Head();
            };
        }

        var result = Of("main", await _ops.RunAsync(_repo.RepoPath, plan, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal((BranchUpdateOutcome.Updated, hasLocalCommit), (result.Outcome, result.NeedsAttention));
        Assert.Equal(hasLocalCommit ? $"{path} is on a commit that no branch or tag has" : null, result.SubmoduleProblem);
        Assert.Equal(hasLocalCommit ? head : next, Head());
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task FileOutsideGitInASubmodule_KeepsThatSubmodule(bool nested, bool fetched, bool recurse)
    {
        const string inner = "inner";
        const string path = SubmoduleTestHelpers.SubmodulePath;
        using var child = SubmoduleTestHelpers.CreateChild();
        using var grandchild = SubmoduleTestHelpers.CreateChild();
        child.Run("submodule", "--quiet", "add", grandchild.RepoPath, inner);
        child.Commit("Add nested submodule");
        AddSubmodule(child);
        _repo.Run("config", "fetch.recurseSubmodules", fetched ? "true" : "false");
        var changed = nested ? grandchild : child;
        changed.WriteFile("my.cfg", "theirs");
        changed.Commit("Add my.cfg");
        if (nested)
        {
            child.Run("-C", inner, "pull", "--quiet", "origin", "main");
            child.Commit("Move nested submodule");
        }

        PublishSubmodule();
        if (recurse)
        {
            SetSubmoduleRecurse();
        }

        var folder = nested ? $"{path}/{inner}" : path;
        var exclude = _repo.Run("-C", folder, "rev-parse", "--path-format=absolute", "--git-path", "info/exclude").StandardOutput.Trim();
        Directory.CreateDirectory(Path.GetDirectoryName(exclude)!);
        File.AppendAllText(exclude, "my.cfg\n");
        File.WriteAllText(PathOf($"{folder}/my.cfg"), "mine");
        var head = _repo.Run("-C", folder, "rev-parse", "HEAD").StandardOutput;

        var result = Of("main", await UpdateAsync());

        Assert.Equal("mine", File.ReadAllText(PathOf($"{folder}/my.cfg")));
        Assert.Equal((BranchUpdateOutcome.Updated, true), (result.Outcome, result.NeedsAttention));
        Assert.Equal($"the update would overwrite {folder}/my.cfg, not in git", result.SubmoduleProblem);
        Assert.Equal(head, _repo.Run("-C", folder, "rev-parse", "HEAD").StandardOutput);
    }

    [Theory]
    [InlineData("rebase", "rebase.autostash")]
    [InlineData("merge", "merge.autostash")]
    public async Task SubmoduleAutostash_ThatWouldLoseFiles_KeepsThatSubmodule(string update, string autostash)
    {
        const string path = SubmoduleTestHelpers.SubmodulePath;
        using var child = SubmoduleTestHelpers.CreateChild();
        child.WriteFile("keep.txt", "keep");
        child.Commit("Add keep.txt");
        AddSubmodule(child);
        child.WriteFile("new.txt", "new");
        child.Commit("Add new.txt");
        PublishSubmodule();
        _repo.Run("config", $"submodule.{path}.update", update);
        _repo.Run("-C", path, "config", autostash, "true");
        var exclude = _repo.Run("-C", path, "rev-parse", "--path-format=absolute", "--git-path", "info/exclude").StandardOutput.Trim();
        Directory.CreateDirectory(Path.GetDirectoryName(exclude)!);
        File.AppendAllText(exclude, "*.ign\n");
        var head = _repo.Run("-C", path, "rev-parse", "HEAD").StandardOutput;
        var plan = await PlanAsync();
        _ops.BeforeSubmodulesForTests = () =>
        {
            File.WriteAllText(PathOf($"{path}/staged"), "staged");
            _repo.Run("-C", path, "add", "staged");
            File.Delete(PathOf($"{path}/staged"));
            Directory.CreateDirectory(PathOf($"{path}/staged"));
            File.WriteAllText(PathOf($"{path}/staged/mine.ign"), "mine");
        };

        var result = Of("main", await _ops.RunAsync(_repo.RepoPath, plan, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("mine", File.ReadAllText(PathOf($"{path}/staged/mine.ign")));
        Assert.Contains("staged/mine.ign", result.SubmoduleProblem);
        Assert.Equal(head, _repo.Run("-C", path, "rev-parse", "HEAD").StandardOutput);
    }

    [Fact]
    public async Task NestedSubmodules_MoveWithTheirParent()
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        using var grandchild = SubmoduleTestHelpers.CreateChild();
        child.Run("submodule", "--quiet", "add", grandchild.RepoPath, "inner");
        child.Commit("Add nested submodule");
        AddSubmodule(child);
        grandchild.WriteFile("new.txt", "new");
        grandchild.Commit("Add new.txt");
        child.Run("-C", "inner", "pull", "--quiet", "origin", "main");
        child.Commit("Move nested submodule");
        PublishSubmodule();

        var result = Of("main", await UpdateAsync());

        Assert.Null(result.SubmoduleProblem);
        Assert.True(File.Exists(PathOf($"{SubmoduleTestHelpers.SubmodulePath}/inner/new.txt")));
        Assert.Empty(_repo.Run("status", "--porcelain").StandardOutput);
    }

    [Fact]
    public async Task CommitInANestedSubmodule_IsNotLostWithSubmoduleRecurse()
    {
        const string path = SubmoduleTestHelpers.SubmodulePath;
        const string nested = $"{path}/inner";
        using var child = SubmoduleTestHelpers.CreateChild();
        using var grandchild = SubmoduleTestHelpers.CreateChild();
        child.Run("submodule", "--quiet", "add", grandchild.RepoPath, "inner");
        child.Commit("Add nested submodule");
        AddSubmodule(child);
        grandchild.WriteFile("new.txt", "new");
        grandchild.Commit("Add new.txt");
        child.Run("-C", "inner", "pull", "--quiet", "origin", "main");
        child.Commit("Move nested submodule");
        PublishSubmodule();
        SetSubmoduleRecurse();
        var plan = await PlanAsync();
        var local = "";
        _ops.BeforeSubmodulesForTests = () =>
        {
            _repo.Run("-C", nested, "-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "--allow-empty", "-m", "Only here");
            local = _repo.Run("-C", nested, "rev-parse", "HEAD").StandardOutput;
        };

        var result = Of("main", await _ops.RunAsync(_repo.RepoPath, plan, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(local, _repo.Run("-C", nested, "rev-parse", "HEAD").StandardOutput);
        Assert.Equal($"{nested} is on a commit that no branch or tag has", result.SubmoduleProblem);
    }

    [Fact]
    public async Task StopDuringTheSubmodules_KeepsTheProblemsFoundBefore()
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        using var second = SubmoduleTestHelpers.CreateChild();
        _other.Run("submodule", "--quiet", "add", second.RepoPath, "aaa");
        AddSubmodule(child);
        _repo.Run("config", "submodule.aaa.update", "!true");
        foreach (var changed in new[] { child, second })
        {
            changed.WriteFile("new.txt", "new");
            changed.Commit("Add new.txt");
        }

        _other.Run("-C", "aaa", "pull", "--quiet", "origin", "main");
        PublishSubmodule();
        using var stop = new CancellationTokenSource();
        var log = new StopInFolder(PathOf(SubmoduleTestHelpers.SubmodulePath), stop);
        var ops = new UpdateAllOps(new GitRunner(_repo.Runner.ExecutablePath, log));
        await ops.FetchAsync(_repo.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        var plan = await ops.BuildPlanAsync(_repo.RepoPath, TestContext.Current.CancellationToken);
        ops.BeforeSubmodulesForTests = () => log.Armed = true;

        var result = Of("main", await ops.RunAsync(_repo.RepoPath, plan, cancellationToken: stop.Token));

        Assert.Equal("git did not update aaa; stopped", result.SubmoduleProblem);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("file", "files in libs/kid are in the way")]
    [InlineData("commit", "libs/kid is on a commit that no branch or tag has")]
    public async Task SubmoduleThatUpstreamMovedToAnotherPath_IsCheckedOutThere(string obstacle, string? problem)
    {
        const string path = SubmoduleTestHelpers.SubmodulePath;
        const string moved = "libs/kid";
        using var child = SubmoduleTestHelpers.CreateChild();
        AddSubmodule(child);
        child.WriteFile("new.txt", "new");
        child.Commit("Add new.txt");
        _other.Run("mv", path, moved);
        PublishSubmodule(moved);
        if (obstacle == "file")
        {
            File.AppendAllText(PathOf(".git/info/exclude"), "child.txt\n");
            _repo.WriteFile($"{moved}/child.txt", "mine");
        }
        else if (obstacle == "commit")
        {
            _ops.BeforeSubmodulesForTests = () =>
            {
                _repo.Run("-C", path, "checkout", "--quiet", "--detach");
                _repo.Run("-C", path, "-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "--allow-empty", "-m", "Only here");
            };
        }

        var result = Of("main", await UpdateAsync());

        Assert.Equal((BranchUpdateOutcome.Updated, problem), (result.Outcome, result.SubmoduleProblem));
        Assert.Equal(problem is null, File.Exists(PathOf($"{moved}/new.txt")));
        if (obstacle == "file")
        {
            Assert.Equal("mine", File.ReadAllText(PathOf($"{moved}/child.txt")));
        }
    }

    [Theory]
    [InlineData(".", true)]
    [InlineData(":(glob)libs/*", true)]
    [InlineData("other", false)]
    [InlineData(null, false)]
    public async Task SubmoduleThatUpstreamAdded_IsClonedWhenItIsActive(string? active, bool cloned)
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        if (active is not null)
        {
            _repo.Run("config", "submodule.active", active);
        }

        _other.Run("submodule", "--quiet", "add", child.RepoPath, SubmoduleTestHelpers.SubmodulePath);
        _other.Commit("Add submodule");
        _other.Run("push", "--quiet", "origin", "main");

        var result = Of("main", await UpdateAsync());

        Assert.Equal((BranchUpdateOutcome.Updated, null), (result.Outcome, result.SubmoduleProblem));
        Assert.Equal(cloned, File.Exists(PathOf($"{SubmoduleTestHelpers.SubmodulePath}/child.txt")));
    }

    [Fact]
    public async Task NestedSubmoduleThatUpstreamAdded_IsClonedAfterItsParentMoves()
    {
        const string path = SubmoduleTestHelpers.SubmodulePath;
        using var child = SubmoduleTestHelpers.CreateChild();
        using var grandchild = SubmoduleTestHelpers.CreateChild();
        AddSubmodule(child);
        _repo.Run("-C", path, "config", "submodule.active", ".");
        child.Run("submodule", "--quiet", "add", grandchild.RepoPath, "inner");
        child.Commit("Add nested submodule");
        PublishSubmodule();

        var result = Of("main", await UpdateAsync());

        Assert.Null(result.SubmoduleProblem);
        Assert.True(File.Exists(PathOf($"{path}/inner/child.txt")));
    }

    [Theory]
    [InlineData("none", null)]
    [InlineData("!true", "git did not update aaa")]
    public async Task SubmoduleThatGitLeavesAlone_DoesNotStopTheNextOnes(string update, string? problem)
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        using var second = SubmoduleTestHelpers.CreateChild();
        _other.Run("submodule", "--quiet", "add", second.RepoPath, "aaa");
        AddSubmodule(child);
        _repo.Run("config", "submodule.aaa.update", update);
        foreach (var changed in new[] { child, second })
        {
            changed.WriteFile("new.txt", "new");
            changed.Commit("Add new.txt");
        }

        _other.Run("-C", "aaa", "pull", "--quiet", "origin", "main");
        PublishSubmodule();

        var result = Of("main", await UpdateAsync());

        Assert.Equal(problem, result.SubmoduleProblem);
        Assert.False(File.Exists(PathOf("aaa/new.txt")));
        Assert.True(File.Exists(PathOf($"{SubmoduleTestHelpers.SubmodulePath}/new.txt")));
    }

    [Fact]
    public async Task OptionalSubmoduleThatIsNotOnDisk_IsSkippedAsGitDoes()
    {
        using var child = SubmoduleTestHelpers.CreateChild();
        using var second = SubmoduleTestHelpers.CreateChild();
        _other.Run("submodule", "--quiet", "add", second.RepoPath, "aaa");
        _other.Run("config", "--file", ".gitmodules", "submodule.aaa.update", "none");
        AddSubmodule(child);
        _repo.Run("config", "submodule.active", ".");
        child.WriteFile("new.txt", "new");
        child.Commit("Add new.txt");
        PublishSubmodule();

        var result = Of("main", await UpdateAsync());

        Assert.Null(result.SubmoduleProblem);
        Assert.False(File.Exists(PathOf("aaa/child.txt")));
        Assert.True(File.Exists(PathOf($"{SubmoduleTestHelpers.SubmodulePath}/new.txt")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CommitInANestedSubmoduleThatUpstreamAddsBack_IsNotLost(bool onDisk)
    {
        const string path = SubmoduleTestHelpers.SubmodulePath;
        const string nested = $"{path}/inner";
        using var child = SubmoduleTestHelpers.CreateChild();
        using var grandchild = SubmoduleTestHelpers.CreateChild();
        child.Run("submodule", "--quiet", "add", grandchild.RepoPath, "inner");
        child.Commit("Add nested submodule");
        AddSubmodule(child);
        child.Run("rm", "--quiet", "inner");
        child.Commit("Remove nested submodule");
        PublishSubmodule();
        await UpdateAsync();
        _repo.Run("-C", nested, "checkout", "--quiet", "--detach");
        _repo.Run("-C", nested, "-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "--allow-empty", "-m", "Only here");
        var local = _repo.Run("-C", nested, "rev-parse", "HEAD").StandardOutput;
        var gitFolder = _repo.Run("-C", nested, "rev-parse", "--absolute-git-dir").StandardOutput.Trim();
        if (!onDisk)
        {
            TestDirectory.Delete(PathOf(nested));
        }

        child.Run("revert", "--no-edit", "HEAD");
        PublishSubmodule();

        var result = Of("main", await UpdateAsync());

        Assert.Equal(local, _repo.Run("--git-dir", gitFolder, "--work-tree", ".", "rev-parse", "HEAD").StandardOutput);
        Assert.Equal($"{nested} is on a commit that no branch or tag has", result.SubmoduleProblem);
        Assert.Empty(_repo.Run("-C", path, "diff", "--name-only", "HEAD", "--", ".gitmodules").StandardOutput);
        Assert.Contains("inner", _repo.Run("-C", path, "ls-tree", "--name-only", "HEAD").StandardOutput);
    }

    [Fact]
    public async Task SubmoduleCommitThatNoBranchHas_IsFetchedByItsSha()
    {
        const string path = SubmoduleTestHelpers.SubmodulePath;
        using var child = SubmoduleTestHelpers.CreateChild();
        AddSubmodule(child);
        _repo.Run("config", "fetch.recurseSubmodules", "false");
        child.WriteFile("new.txt", "new");
        child.Commit("Add new.txt");
        PublishSubmodule();
        child.Run("reset", "--quiet", "--hard", "HEAD^");
        child.Run("config", "uploadpack.allowAnySHA1InWant", "true");

        var result = Of("main", await UpdateAsync());

        Assert.Null(result.SubmoduleProblem);
        Assert.True(File.Exists(PathOf($"{path}/new.txt")));
    }

    [Fact]
    public async Task SubmoduleCommitThatCannotBeFetched_KeepsTheSubmodule()
    {
        const string path = SubmoduleTestHelpers.SubmodulePath;
        using var child = SubmoduleTestHelpers.CreateChild();
        AddSubmodule(child);
        _repo.Run("config", "fetch.recurseSubmodules", "false");
        child.WriteFile("new.txt", "new");
        child.Commit("Add new.txt");
        PublishSubmodule();
        _repo.Run("-C", path, "remote", "set-url", "origin", Path.Combine(_worktrees, "missing"));

        var result = Of("main", await UpdateAsync());

        Assert.Equal((BranchUpdateOutcome.Updated, true), (result.Outcome, result.NeedsAttention));
        Assert.NotNull(result.SubmoduleProblem);
        Assert.False(File.Exists(PathOf($"{path}/new.txt")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BranchCheckedOutWithAnotherCase_IsSkipped(bool inAnotherWorktree)
    {
        _repo.Run("config", "core.ignorecase", "true");
        AddTrackingBranch("topic");
        var before = Sha("topic");
        var folder = _repo.RepoPath;
        if (inAnotherWorktree)
        {
            folder = Path.Combine(_worktrees, "topic");
            _repo.Run("worktree", "add", "--quiet", folder, "topic");
        }

        PushCommit("topic", "topic.txt");
        // "git switch Topic" does this on a file system that ignores the case.
        _repo.Run("-C", folder, "symbolic-ref", "HEAD", "refs/heads/Topic");
        try
        {
            var result = Of("topic", await UpdateAsync());

            Assert.Equal(
                (BranchUpdateOutcome.Skipped, "checked out as Topic, a name that differs only in upper and lower case", true),
                (result.Outcome, result.Reason, result.NeedsAttention));
            Assert.Equal(before, Sha("topic"));
        }
        finally
        {
            _repo.Run("symbolic-ref", "HEAD", "refs/heads/main");
        }
    }

    [Fact]
    public async Task SubmoduleOnAnotherCommit_IsAChangeOfTheTree()
    {
        const string path = SubmoduleTestHelpers.SubmodulePath;
        using var child = SubmoduleTestHelpers.CreateChild();
        _repo.Run("submodule", "--quiet", "add", child.RepoPath, path);
        _repo.Commit("Add submodule");
        _repo.Run("push", "--quiet", "origin", "main");
        PushCommit("main", "new.txt");
        SubmoduleTestHelpers.MoveSubmoduleToNewCommit(_repo, child);

        await AssertCurrentIsSkippedAsync("working tree is not clean");
    }

    private async Task<BranchUpdateResult> AssertCurrentIsSkippedAsync(string? reason)
    {
        var before = Sha("main");
        var result = Of("main", await UpdateAsync());
        Assert.Equal(BranchUpdateOutcome.Skipped, result.Outcome);
        if (reason is not null)
        {
            Assert.Equal((reason, true), (result.Reason, result.NeedsAttention));
        }

        Assert.Equal(before, Sha("main"));
        return result;
    }

    private async Task<IReadOnlyList<BranchUpdateResult>> UpdateAsync(string? folder = null)
    {
        folder ??= _repo.RepoPath;
        await _ops.FetchAsync(folder);
        return await _ops.RunAsync(folder, await _ops.BuildPlanAsync(folder));
    }

    private async Task<IReadOnlyList<BranchUpdateStep>> PlanAsync()
    {
        await _ops.FetchAsync(_repo.RepoPath);
        return await _ops.BuildPlanAsync(_repo.RepoPath);
    }

    /// <summary>Both repositories get the submodule, and nested ones too.</summary>
    private void AddSubmodule(TempRepo child)
    {
        _other.Run("submodule", "--quiet", "add", child.RepoPath, SubmoduleTestHelpers.SubmodulePath);
        _other.Commit("Add submodule");
        _other.Run("push", "--quiet", "origin", "main");
        _repo.Run("pull", "--quiet", "--ff-only");
        _repo.Run("submodule", "--quiet", "update", "--init", "--recursive");
    }

    private void SetSubmoduleRecurse()
    {
        foreach (var folder in new[] { ".", SubmoduleTestHelpers.SubmodulePath })
        {
            _repo.Run("-C", folder, "config", "submodule.recurse", "true");
        }
    }

    private void PublishSubmodule(string path = SubmoduleTestHelpers.SubmodulePath)
    {
        _other.Run("-C", path, "pull", "--quiet", "origin", "main");
        _other.Commit("Move submodule");
        _other.Run("push", "--quiet", "origin", "main");
    }

    private void AddTrackingBranch(string name)
    {
        _repo.Run("push", "--quiet", "origin", $"main:refs/heads/{name}");
        _repo.Run("branch", "--track", name, $"origin/{name}");
    }

    private string PushCommit(string branch, string file)
    {
        _other.Run("fetch", "--quiet", "origin");
        _other.Run("checkout", "--quiet", "--detach", $"origin/{branch}");
        _other.WriteFile(file, file);
        _other.Commit($"Add {file}");
        _other.Run("push", "--quiet", "origin", $"HEAD:refs/heads/{branch}");
        return _other.Run("rev-parse", "HEAD").StandardOutput.Trim();
    }

    /// <summary>The branch gets a pushed commit, and the remote then has a copy of it on top of a new commit.</summary>
    /// <returns>The local commit.</returns>
    private string RebaseUpstream(string branch, string file)
    {
        var start = Sha(branch);
        var pushed = PushCommit(branch, "copied.txt");
        _repo.Run("fetch", "--quiet");
        if (branch == "main")
        {
            _repo.Run("merge", "--quiet", "--ff-only", pushed);
        }
        else
        {
            _repo.Run("update-ref", $"refs/heads/{branch}", pushed);
        }

        _other.Run("checkout", "--quiet", "--detach", start);
        _other.WriteFile(file, file);
        _other.Commit("New base");
        _other.Run("cherry-pick", pushed);
        _other.Run("push", "--quiet", "--force", "origin", $"HEAD:refs/heads/{branch}");
        return pushed;
    }

    private static BranchUpdateResult Of(string branch, IReadOnlyList<BranchUpdateResult> results) =>
        results.Single(result => result.Step.Branch == branch);

    private IReadOnlyList<RewriteBackup> Backups() =>
        new RewriteOps(_repo.Runner).ListBackupsAsync(_repo.RepoPath).GetAwaiter().GetResult();

    private string Sha(string revision) => _repo.Run("rev-parse", $"{revision}^{{commit}}").StandardOutput.Trim();

    private string RemoteSha(string branch) => _repo.Run("-C", _remotePath, "rev-parse", $"refs/heads/{branch}").StandardOutput.Trim();

    private string PathOf(string path) => Path.Combine(_repo.RepoPath, path);

    private sealed class StopInFolder(string folder, CancellationTokenSource stop) : ICommandLog
    {
        public bool Armed { get; set; }

        public void Log(CommandLogEntry entry)
        {
            if (Armed && Path.GetFullPath(entry.WorkingDirectory) == Path.GetFullPath(folder))
            {
                stop.Cancel();
            }
        }
    }
}
