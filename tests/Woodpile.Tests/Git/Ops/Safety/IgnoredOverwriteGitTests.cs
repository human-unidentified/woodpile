using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RemoteTestHelpers;
using static Woodpile.Tests.Git.Ops.RewriteTestHelpers;

namespace Woodpile.Tests.Git.Ops;

/// <summary>git writes over an ignored file without a word. Each operation must refuse instead.</summary>
[Trait("Category", "Integration")]
public sealed class IgnoredOverwriteGitTests : IDisposable
{
    private const string Mine = "mine\n";
    private const string Secret = "секрет/app [1].local";

    private readonly TempRepo _repo = new();
    private readonly BranchOps _branches;
    private readonly MergeOps _merges;
    private readonly StashOps _stashes;
    private readonly RewriteOps _rewrites;

    public IgnoredOverwriteGitTests()
    {
        _branches = new BranchOps(_repo.Runner);
        _merges = new MergeOps(_repo.Runner);
        _stashes = new StashOps(_repo.Runner);
        _rewrites = new RewriteOps(_repo.Runner);
        SharedStart.CopyTo(_repo, nameof(IgnoredOverwriteGitTests), repo =>
        {
            repo.WriteFile(".gitignore", "*.local\nthing\n");
            repo.WriteFile("file.txt", "base\n");
            repo.Commit("Base");
        });
    }

    public void Dispose() => _repo.Dispose();

    [Theory]
    [InlineData("checkout")]
    [InlineData("new branch")]
    [InlineData("remote as local")]
    [InlineData("detached")]
    public async Task Switch_Refuses(string way)
    {
        CommitOnSide(Secret);
        _repo.WriteFile(Secret, Mine);

        await AssertGitRefusesAsync(() => way switch
        {
            "checkout" => _branches.CheckoutAsync(_repo.RepoPath, "side"),
            "new branch" => _branches.CreateAndCheckoutAsync(_repo.RepoPath, "new", "side"),
            "remote as local" => _branches.CheckoutRemoteAsLocalAsync(_repo.RepoPath, "new", "side", track: false),
            _ => _merges.CheckoutDetachedAsync(_repo.RepoPath, "side"),
        });
    }

    // Each case: the side branch has "target". The user has the ignored file "disk".
    [Theory]
    [InlineData(Secret, Secret, Secret, MergeMode.Default, false)]
    [InlineData(Secret, Secret, Secret, MergeMode.Default, true)]
    [InlineData(Secret, Secret, Secret, MergeMode.NoFastForward, false)]
    [InlineData(Secret, Secret, Secret, MergeMode.Squash, true)]
    [InlineData("thing", "thing/a/b.txt", "thing/", MergeMode.Default, true)]
    [InlineData("thing/b.txt", "thing", "thing", MergeMode.Default, true)]
    public async Task Merge_Refuses(string target, string disk, string named, MergeMode mode, bool diverged)
    {
        CommitOnSide(target);
        if (diverged)
        {
            CommitFile("other.txt", "other\n");
        }

        _repo.WriteFile(disk, Mine);

        await AssertRefusedAsync(() => _merges.MergeAsync(_repo.RepoPath, "side", mode), disk, named);
    }

    [Fact]
    public async Task Merge_ChangeOfAFileThatIsIgnoredHere_Refuses()
    {
        CommitFile(Secret, "one\n");
        _repo.Run("switch", "--quiet", "-c", "side");
        CommitFile(Secret, "two\n");
        _repo.Run("switch", "--quiet", "main");
        StopTracking(Secret);

        await AssertRefusedAsync(() => _merges.MergeAsync(_repo.RepoPath, "side"));
    }

    [Fact]
    public async Task Merge_FileThatTheOtherSideDidNotChange_Merges()
    {
        CommitFile(Secret, "one\n");
        CommitOnSide("other.txt");
        StopTracking(Secret);

        await _merges.MergeAsync(_repo.RepoPath, "side", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Mine, ReadText(_repo, Secret));
        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "other.txt")));
    }

    [Fact]
    public async Task Rebase_FileOfTheNewBase_Refuses()
    {
        CommitOnSide(Secret);
        CommitFile("other.txt", "other\n");
        _repo.WriteFile(Secret, Mine);

        await AssertRefusedAsync(() => _merges.RebaseAsync(_repo.RepoPath, "side"));
    }

    [Fact]
    public async Task Rebase_FileThatTheBranchAddsAndDeletes_Refuses()
    {
        CommitOnSide("other.txt");
        CommitFile(Secret, "one\n");
        StopTracking(Secret);

        await AssertRefusedAsync(() => _merges.RebaseAsync(_repo.RepoPath, "side"));
    }

    [Fact]
    public async Task Rebase_UpToDate_DoesNotRefuse()
    {
        CommitFile(Secret, "one\n");
        _repo.Branch("side");
        StopTracking(Secret);
        var head = Head(_repo);

        await _merges.RebaseAsync(_repo.RepoPath, "side", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Mine, ReadText(_repo, Secret));
        Assert.Equal(head, Head(_repo));
    }

    [Theory]
    [InlineData("reword")]
    [InlineData("fixup")]
    [InlineData("drop")]
    public async Task HistoryEdit_BeforeTheFileWasDeleted_Refuses(string action)
    {
        CommitFile(Secret, "one\n");
        CommitFile("other.txt", "other\n");
        var target = Head(_repo);
        StopTracking(Secret);
        var editor = AppExecutableLocator.Locate();

        await AssertRefusedAsync(() => action switch
        {
            "reword" => _rewrites.RewordAsync(_repo.RepoPath, target, "New message", editor),
            "fixup" => _rewrites.FixupAsync(_repo.RepoPath, target, editor),
            _ => _rewrites.DropAsync(_repo.RepoPath, target, editor),
        });
    }

    [Fact]
    public async Task HistoryEdit_AfterTheFileWasDeleted_Works()
    {
        CommitFile(Secret, "one\n");
        StopTracking(Secret);
        CommitFile("other.txt", "other\n");

        await _rewrites.DropAsync(_repo.RepoPath, Head(_repo), AppExecutableLocator.Locate(), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Mine, ReadText(_repo, Secret));
        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, "other.txt")));
    }

    [Fact]
    public async Task CherryPick_Refuses()
    {
        CommitOnSide(Secret);
        _repo.WriteFile(Secret, Mine);

        await AssertRefusedAsync(() => _merges.CherryPickAsync(_repo.RepoPath, Sha("side")));
    }

    [Fact]
    public async Task Revert_OfTheCommitThatDeletedTheFile_Refuses()
    {
        CommitFile(Secret, "one\n");
        StopTracking(Secret);

        await AssertRefusedAsync(() => _merges.RevertAsync(_repo.RepoPath, Head(_repo)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Stash_Refuses(bool pop)
    {
        _repo.WriteFile(Secret, "stashed\n");
        _repo.Run("add", "--force", "--", Secret);
        _repo.Run("stash", "push", "--quiet");
        _repo.WriteFile(Secret, Mine);

        await AssertRefusedAsync(() => pop
            ? _stashes.PopAsync(_repo.RepoPath, "stash@{0}")
            : _stashes.ApplyAsync(_repo.RepoPath, "stash@{0}"));

        Assert.Single(await _stashes.ListAsync(_repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(RepoState.Merging)]
    [InlineData(RepoState.Rebasing)]
    [InlineData(RepoState.CherryPicking)]
    [InlineData(RepoState.Reverting)]
    [InlineData(RepoState.Clean)]
    public async Task Abort_FileMadeAgainDuringTheOperation_Refuses(RepoState state)
    {
        StopOnConflictWithoutTheSecret(state);
        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, Secret)));
        _repo.WriteFile(Secret, Mine);

        await AssertRefusedAsync(() => _merges.AbortAsync(_repo.RepoPath, state));

        File.Delete(Path.Combine(_repo.RepoPath, Secret));
        await _merges.AbortAsync(_repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("tracked\n", ReadText(_repo, Secret));
    }

    [Theory]
    [InlineData("--merge", false)]
    [InlineData("--merge", true)]
    [InlineData("--apply", false)]
    [InlineData("--apply", true)]
    public async Task RebaseGoesOn_FileOfALaterCommit_Refuses(string backend, bool skip)
    {
        ChangeOnBothSides();
        CommitFile("other.txt", "other\n");
        CommitFile(Secret, "tracked\n");
        RunToConflict("rebase", backend, "side");
        _repo.WriteFile(Secret, Mine);

        await AssertGoesOnOnlyWithoutTheSecretAsync(skip);

        Assert.Equal("tracked\n", ReadText(_repo, Secret));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RebaseGoesOn_ResetToACommitWithTheFile_Refuses(bool skip)
    {
        CommitFile(Secret, "tracked\n");
        _repo.Run("switch", "--quiet", "-c", "topic");
        _repo.Run("rm", "--quiet", "--", Secret);
        _repo.Run("commit", "--quiet", "-m", "Delete");
        CommitFile("file.txt", "topic\n");
        _repo.Run("switch", "--quiet", "-c", "side", "main");
        CommitFile("file.txt", "side\n");
        _repo.Run("switch", "--quiet", "main");
        CommitFile("other.txt", "other\n");
        _repo.Run("merge", "--quiet", "--no-edit", "topic");
        RunToConflict("rebase", "--rebase-merges", "side");
        _repo.WriteFile(Secret, Mine);

        await AssertGoesOnOnlyWithoutTheSecretAsync(skip);
    }

    [Theory]
    [InlineData("continue")]
    [InlineData("skip")]
    [InlineData("abort")]
    public async Task RebaseWithAutostash_FileOfTheStash_Refuses(string way)
    {
        ChangeOnBothSides();
        _repo.WriteFile(Secret, "stashed\n");
        _repo.Run("add", "--force", "--", Secret);
        RunToConflict("rebase", "--autostash", "side");
        _repo.WriteFile(Secret, Mine);

        if (way == "abort")
        {
            await AssertRefusedAsync(() => _merges.AbortAsync(_repo.RepoPath, RepoState.Rebasing));
            File.Delete(Path.Combine(_repo.RepoPath, Secret));
            await _merges.AbortAsync(_repo.RepoPath, RepoState.Rebasing, cancellationToken: TestContext.Current.CancellationToken);
        }
        else
        {
            await AssertGoesOnOnlyWithoutTheSecretAsync(way == "skip");
        }

        Assert.Equal("stashed\n", ReadText(_repo, Secret));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RebaseGoesOn_NoLaterCommitWritesTheFile_Works(bool skip)
    {
        CommitFile(Secret, "tracked\n");
        _repo.Run("switch", "--quiet", "-c", "side");
        _repo.Run("rm", "--quiet", "--", Secret);
        CommitFile("file.txt", "side\n");
        _repo.Run("switch", "--quiet", "main");
        CommitFile("file.txt", "main\n");
        CommitFile("other.txt", "other\n");
        RunToConflict("rebase", "side");
        _repo.WriteFile(Secret, Mine);

        await GoOnAsync(skip);

        Assert.Equal(Mine, ReadText(_repo, Secret));
        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "other.txt")));
    }

    private void ChangeOnBothSides()
    {
        _repo.Run("switch", "--quiet", "-c", "side");
        CommitFile("file.txt", "side\n");
        _repo.Run("switch", "--quiet", "main");
        CommitFile("file.txt", "main\n");
    }

    private Task GoOnAsync(bool skip)
    {
        if (skip)
        {
            return _merges.SkipAsync(_repo.RepoPath, RepoState.Rebasing);
        }

        _repo.WriteFile("file.txt", "resolved\n");
        _repo.Run("add", "--", "file.txt");
        return _merges.ContinueAsync(_repo.RepoPath, RepoState.Rebasing);
    }

    private async Task AssertGoesOnOnlyWithoutTheSecretAsync(bool skip)
    {
        await AssertRefusedAsync(() => GoOnAsync(skip));

        File.Delete(Path.Combine(_repo.RepoPath, Secret));
        await GoOnAsync(skip);
        Assert.False(Directory.Exists(Path.Combine(_repo.RepoPath, ".git", "rebase-merge")));
        Assert.False(Directory.Exists(Path.Combine(_repo.RepoPath, ".git", "rebase-apply")));
    }

    [Theory]
    [InlineData("ff only")]
    [InlineData("merge")]
    [InlineData("rebase")]
    [InlineData("upstream ff only")]
    [InlineData("upstream merge")]
    [InlineData("upstream rebase")]
    public async Task Pull_Refuses(string way)
    {
        await WithRemoteAsync(async (repo, other) =>
        {
            CommitFile(other, Secret, "theirs\n");
            other.Run("push", "--quiet", "origin", "main");
            if (!way.EndsWith("ff only", StringComparison.Ordinal))
            {
                CommitFile(repo, "other.txt", "other\n");
            }

            File.AppendAllText(Path.Combine(repo.RepoPath, ".git", "info", "exclude"), "*.local\n");
            repo.WriteFile(Secret, Mine);

            await AssertRefusedAsync(() => PullAsync(repo, way), repo: repo);
        });
    }

    [Theory]
    [InlineData("merge", "true")]
    [InlineData("merge", "false")]
    [InlineData("rebase", "true")]
    [InlineData("rebase", "false")]
    [InlineData("upstream rebase", "true")]
    [InlineData("upstream rebase", "false")]
    public async Task Pull_WithLocalChanges_Refuses(string way, string autostash)
    {
        await WithRemoteAsync(async (repo, other) =>
        {
            CommitFile(other, Secret, "theirs\n");
            other.Run("push", "--quiet", "origin", "main");
            repo.Run("config", "pull.autoStash", autostash);
            repo.WriteFile("file.txt", "edited\n");
            IgnoreSecret(repo);
            repo.WriteFile(Secret, Mine);

            if (autostash == "false" && way != "merge")
            {
                // As "git pull", the pull refuses the changed tree before it fetches the commits to check.
                var error = await Assert.ThrowsAsync<GitException>(() => PullAsync(repo, way));
                Assert.Contains("cannot pull with rebase", error.StandardError, StringComparison.Ordinal);
                Assert.Equal(Mine, ReadText(repo, Secret));
            }
            else
            {
                await AssertRefusedAsync(() => PullAsync(repo, way), repo: repo);
            }

            Assert.Equal("edited\n", ReadText(repo, "file.txt"));
        });
    }

    [Theory]
    [InlineData("merge")]
    [InlineData("rebase")]
    [InlineData("upstream rebase")]
    public async Task Pull_NothingNew_DoesNotRefuse(string way)
    {
        await WithRemoteAsync(async (repo, _) =>
        {
            CommitFile(repo, Secret, "one\n");
            repo.Run("push", "--quiet", "origin", "main");
            StopTracking(repo, Secret);
            File.AppendAllText(Path.Combine(repo.RepoPath, ".git", "info", "exclude"), "*.local\n");
            var head = Head(repo);

            await PullAsync(repo, way);

            Assert.Equal(Mine, ReadText(repo, Secret));
            Assert.Equal(head, Head(repo));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rebase_BothSidesStoppedTracking_Works(bool pull)
    {
        await WithRemoteAsync(async (repo, other) =>
        {
            CommitFile(repo, Secret, "one\n");
            repo.Run("push", "--quiet", "origin", "main");
            other.Run("pull", "--quiet");
            other.Run("rm", "--quiet", "--", Secret);
            CommitFile(other, "squashed.txt", "x\n");
            other.Run("push", "--quiet", "origin", "main");
            StopTracking(repo, Secret);
            CommitFile(repo, "other.txt", "other\n");
            IgnoreSecret(repo);
            repo.Run("fetch", "--quiet");

            await (pull ? PullAsync(repo, "rebase") : new MergeOps(repo.Runner).RebaseAsync(repo.RepoPath, "origin/main"));

            Assert.Equal(Mine, ReadText(repo, Secret));
            Assert.True(File.Exists(Path.Combine(repo.RepoPath, "squashed.txt")));
        });
    }

    [Fact]
    public async Task Rebase_NewBaseAlreadyHasTheCommitsOfTheFile_Works()
    {
        _repo.Run("switch", "--quiet", "-c", "side");
        CommitFile("first.txt", "x\n");
        _repo.Run("switch", "--quiet", "main");
        CommitFile(Secret, "one\n");
        var added = Head(_repo);
        StopTracking(Secret);
        var deleted = Head(_repo);
        CommitFile("other.txt", "other\n");
        File.Delete(Path.Combine(_repo.RepoPath, Secret));
        _repo.Run("switch", "--quiet", "side");
        _repo.Run("cherry-pick", added, deleted);
        _repo.Run("switch", "--quiet", "main");
        _repo.WriteFile(Secret, Mine);

        await _merges.RebaseAsync(_repo.RepoPath, "side", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(Mine, ReadText(_repo, Secret));
        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, "first.txt")));
    }

    [Theory]
    [InlineData("merge")]
    [InlineData("cherry-pick")]
    [InlineData("revert")]
    [InlineData("stash")]
    public async Task FileThatWasRenamedHere_IsNotInTheWay(string way)
    {
        const string text = "1\n2\n3\n4\n5\n6\n7\n8\n9\n";
        PrepareChangeOfRenamedFile(way, text, "renamed.txt");

        await RunOnRenamedAsync(way);

        Assert.Equal(Mine, ReadText(_repo, Secret));
        Assert.Equal(text + "10\n", ReadText(_repo, "renamed.txt"));
    }

    [Theory]
    [InlineData("merge", "merge.renames")]
    [InlineData("cherry-pick", "diff.renames")]
    [InlineData("stash", "merge.renames")]
    public async Task FileThatWasRenamedHere_RenamesAreOff_Refuses(string way, string setting)
    {
        PrepareChangeOfRenamedFile(way, "1\n2\n3\n4\n5\n6\n7\n8\n9\n", "renamed.txt");
        _repo.Run("config", setting, "false");

        await AssertRefusedAsync(() => RunOnRenamedAsync(way));
    }

    // git does not follow the rename of an empty file in a merge, but "git diff" does.
    [Fact]
    public async Task FileThatWasRenamedHere_EmptyFile_Refuses()
    {
        PrepareChangeOfRenamedFile("merge", string.Empty, "renamed.txt");

        await AssertRefusedAsync(() => RunOnRenamedAsync("merge"));
    }

    [Theory]
    [InlineData(RepoState.CherryPicking)]
    [InlineData(RepoState.Reverting)]
    [InlineData(RepoState.Rebasing)]
    public async Task Skip_FileThatTheStoppedCommitDeleted_Refuses(RepoState state)
    {
        if (state == RepoState.Rebasing)
        {
            CommitFile(Secret, "tracked\n");
            _repo.Run("switch", "--quiet", "-c", "side");
            CommitFile("file.txt", "side\n");
            _repo.Run("switch", "--quiet", "main");
            _repo.Run("rm", "--quiet", "--", Secret);
            CommitFile("file.txt", "main\n");
            RunToConflict("rebase", "side");
        }
        else
        {
            StopOnConflictWithoutTheSecret(state);
        }

        Assert.False(File.Exists(Path.Combine(_repo.RepoPath, Secret)));
        _repo.WriteFile(Secret, Mine);

        await AssertRefusedAsync(() => _merges.SkipAsync(_repo.RepoPath, state));

        File.Delete(Path.Combine(_repo.RepoPath, Secret));
        await _merges.SkipAsync(_repo.RepoPath, state, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("tracked\n", ReadText(_repo, Secret));
    }

    [Fact]
    public async Task Merge_IntoABranchWithNoCommit_Refuses()
    {
        CommitOnSide("new.local");
        _repo.Run("switch", "--quiet", "--orphan", "empty");
        File.AppendAllText(Path.Combine(_repo.RepoPath, ".git", "info", "exclude"), "*.local\n");
        _repo.WriteFile("new.local", Mine);

        var error = await Record.ExceptionAsync(() => _merges.MergeAsync(_repo.RepoPath, "side", cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(Mine, ReadText(_repo, "new.local"));
        Assert.IsType<InvalidOperationException>(error);
    }

    // git keeps a file outside the sparse checkout, except when the merge stops on a conflict in it.
    [Theory]
    [InlineData("merge", false)]
    [InlineData("merge", true)]
    [InlineData("cherry-pick", false)]
    [InlineData("cherry-pick", true)]
    [InlineData("rebase", false)]
    [InlineData("abort", false)]
    public async Task FileOutsideTheSparseCheckout_IsRefusedOnlyWhenGitWritesIt(string way, bool conflict)
    {
        const string outside = "out/app.local";
        _repo.WriteFile("in/a.txt", "a\n");
        _repo.Commit("In");
        if (conflict || way == "abort")
        {
            CommitFile(outside, "one\n");
        }

        _repo.Run("switch", "--quiet", "-c", "side");
        if (way == "abort")
        {
            _repo.Run("rm", "--quiet", "--", outside);
            CommitFile("file.txt", "side\n");
        }
        else
        {
            CommitFile(outside, "two\n");
        }

        _repo.Run("switch", "--quiet", "main");
        if (conflict)
        {
            _repo.Run("rm", "--quiet", "--", outside);
        }

        CommitFile("file.txt", "main\n");
        _repo.Run("sparse-checkout", "set", "--cone", "in");
        if (way == "abort")
        {
            RunToConflict("merge", "side");
        }

        _repo.WriteFile(outside, Mine);
        Task Run() => way switch
        {
            "merge" => _merges.MergeAsync(_repo.RepoPath, "side"),
            "cherry-pick" => _merges.CherryPickAsync(_repo.RepoPath, Sha("side")),
            "rebase" => _merges.RebaseAsync(_repo.RepoPath, "side"),
            _ => _merges.AbortAsync(_repo.RepoPath, RepoState.Merging),
        };

        if (conflict)
        {
            await AssertRefusedAsync(Run, outside, outside);
        }
        else
        {
            await Run();
            Assert.Equal(Mine, ReadText(_repo, outside));
        }
    }

    [Theory]
    [InlineData("merge")]
    [InlineData("rebase")]
    [InlineData("cherry-pick")]
    [InlineData("abort")]
    public async Task LinkedWorktree_KeepsAnIgnoredFile(string way)
    {
        const string local = "app.local";
        if (way == "abort")
        {
            CommitFile(local, "tracked\n");
            _repo.Run("switch", "--quiet", "-c", "side");
            _repo.Run("rm", "--quiet", "--", local);
            CommitFile("file.txt", "side\n");
            _repo.Run("switch", "--quiet", "main");
        }
        else
        {
            CommitOnSide(local);
        }

        await WithLinkedWorktreeAsync(async worktree =>
        {
            var path = Path.Combine(worktree, local);
            if (way == "abort")
            {
                File.WriteAllText(Path.Combine(worktree, "file.txt"), "worktree\n");
                _repo.Run("-C", worktree, "commit", "--quiet", "-a", "-m", "Worktree");
                await _merges.MergeAsync(worktree, "side", cancellationToken: TestContext.Current.CancellationToken);
                Assert.False(File.Exists(path));
            }

            File.WriteAllText(path, Mine);
            var head = _repo.Run("-C", worktree, "rev-parse", "HEAD").StandardOutput;

            var token = TestContext.Current.CancellationToken;
            var error = await Record.ExceptionAsync(() => way switch
            {
                "merge" => _merges.MergeAsync(worktree, "side", cancellationToken: token),
                "rebase" => _merges.RebaseAsync(worktree, "side", cancellationToken: token),
                "cherry-pick" => _merges.CherryPickAsync(worktree, Sha("side"), cancellationToken: token),
                _ => _merges.AbortAsync(worktree, RepoState.Merging, cancellationToken: token),
            });

            Assert.Equal(Mine, File.ReadAllText(path));
            Assert.Equal(head, _repo.Run("-C", worktree, "rev-parse", "HEAD").StandardOutput);
            Assert.Contains($"not in git: {local}. ", Assert.IsType<InvalidOperationException>(error).Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task LinkedWorktree_ScansNameTheIgnoredFile()
    {
        const string local = "app.local";
        CommitOnSide(local);

        await WithLinkedWorktreeAsync(async worktree =>
        {
            _repo.Run("-C", worktree, "reset", "--quiet", "--hard", "side");
            var backup = await _rewrites.CreateBackupAsync(worktree, cancellationToken: TestContext.Current.CancellationToken);
            _repo.Run("-C", worktree, "reset", "--quiet", "--hard", "main");
            File.WriteAllText(Path.Combine(worktree, local), Mine);
            var reset = new HardResetOps(
                await RepoSession.OpenAsync(_repo.Runner, worktree, cancellationToken: TestContext.Current.CancellationToken), new FakeBin());

            var resetScan = await reset.ScanAsync("side", TestContext.Current.CancellationToken);
            var restoreScan = await _rewrites.ScanRestoreAsync(worktree, backup.RefName, stashLocalChanges: false, TestContext.Current.CancellationToken);

            Assert.Contains(local, resetScan.Files);
            Assert.Contains(local, restoreScan.Files);
        });
    }

    private async Task WithLinkedWorktreeAsync(Func<string, Task> test)
    {
        var parent = Directory.CreateTempSubdirectory("woodpile-worktree-").FullName;
        try
        {
            var worktree = Path.Combine(parent, "linked");
            _repo.Run("worktree", "add", "--quiet", "-b", "linked", worktree, "main");
            await test(worktree);
        }
        finally
        {
            TestDirectory.Delete(parent);
        }
    }

    private static void IgnoreSecret(TempRepo repo) =>
        File.AppendAllText(Path.Combine(repo.RepoPath, ".git", "info", "exclude"), "*.local\n");

    // The file at the path of the secret is renamed on main, and another commit or a stash changes it under the old name.
    private void PrepareChangeOfRenamedFile(string way, string text, string newName)
    {
        if (way == "revert")
        {
            CommitFile(Secret, text + "10\n");
            CommitFile(Secret, text);
            _repo.Run("tag", "changed");
        }
        else
        {
            CommitFile(Secret, text);
            _repo.Run("switch", "--quiet", "-c", "side");
            if (way == "stash")
            {
                _repo.WriteFile(Secret, text + "10\n");
                _repo.Run("stash", "push", "--quiet");
            }
            else
            {
                CommitFile(Secret, text + "10\n");
            }

            _repo.Run("switch", "--quiet", "main");
        }

        _repo.Run("mv", "--", Secret, newName);
        _repo.Run("commit", "--quiet", "-m", "Rename");
        _repo.WriteFile(Secret, Mine);
    }

    private Task RunOnRenamedAsync(string way) => way switch
    {
        "merge" => _merges.MergeAsync(_repo.RepoPath, "side"),
        "cherry-pick" => _merges.CherryPickAsync(_repo.RepoPath, Sha("side")),
        "revert" => _merges.RevertAsync(_repo.RepoPath, Sha("changed")),
        _ => _stashes.ApplyAsync(_repo.RepoPath, "stash@{0}"),
    };

    private static Task PullAsync(TempRepo repo, string way)
    {
        var remotes = new RemoteOps(repo.Runner);
        return way switch
        {
            "ff only" => remotes.PullWithOptionsAsync(repo.RepoPath, new PullOptions("origin", "main", FastForwardOnly: true)),
            "merge" => remotes.PullWithOptionsAsync(repo.RepoPath, new PullOptions("origin", "main")),
            "rebase" => remotes.PullWithOptionsAsync(repo.RepoPath, new PullOptions("origin", "main", Rebase: true)),
            "upstream ff only" => remotes.PullWithOptionsAsync(repo.RepoPath, new PullOptions(FastForwardOnly: true)),
            "upstream merge" => remotes.PullWithOptionsAsync(repo.RepoPath, new PullOptions()),
            _ => remotes.PullWithOptionsAsync(repo.RepoPath, new PullOptions(Rebase: true)),
        };
    }

    private static async Task WithRemoteAsync(Func<TempRepo, TempRepo, Task> test)
    {
        using var repo = new TempRepo();
        using var other = new TempRepo();
        var bare = CreateBareRemote();
        try
        {
            SeedRemote(repo, other, bare);
            await test(repo, other);
        }
        finally
        {
            DeleteDirectory(bare);
        }
    }

    private void StopOnConflictWithoutTheSecret(RepoState state)
    {
        CommitFile(Secret, "tracked\n");
        if (state == RepoState.Reverting)
        {
            // The revert deletes the file again and stops on file.txt.
            _repo.Run("rm", "--quiet", "--", Secret);
            _repo.Run("commit", "--quiet", "-m", "Delete");
            _repo.WriteFile(Secret, "tracked\n");
            _repo.WriteFile("file.txt", "two\n");
            _repo.Run("add", "--force", "--", Secret, "file.txt");
            _repo.Run("commit", "--quiet", "-m", "Add");
            CommitFile("file.txt", "three\n");
            RunToConflict("revert", "--no-edit", "HEAD~1");
            return;
        }

        _repo.Run("switch", "--quiet", "-c", "side");
        _repo.Run("rm", "--quiet", "--", Secret);
        CommitFile("file.txt", "side\n");
        _repo.Run("switch", "--quiet", "main");
        CommitFile("file.txt", "main\n");
        RunToConflict(state switch
        {
            RepoState.Merging => ["merge", "side"],
            RepoState.Rebasing => ["rebase", "side"],
            RepoState.CherryPicking => ["cherry-pick", "side"],
            _ => ["merge", "--squash", "side"],
        });
    }

    private void RunToConflict(params string[] arguments) =>
        Assert.Throws<GitException>(() => _repo.Run(arguments));

    private async Task AssertGitRefusesAsync(Func<Task> operation)
    {
        var head = Head(_repo);
        var error = await Assert.ThrowsAsync<GitException>(operation);

        Assert.Contains("would be overwritten", error.StandardError, StringComparison.Ordinal);
        Assert.Equal(Mine, ReadText(_repo, Secret));
        Assert.Equal(head, Head(_repo));
    }

    private async Task AssertRefusedAsync(Func<Task> operation, string disk = Secret, string named = Secret, TempRepo? repo = null)
    {
        repo ??= _repo;
        var head = Head(repo);
        var error = await Record.ExceptionAsync(operation);

        Assert.Equal(Mine, ReadText(repo, disk));
        Assert.Equal(head, Head(repo));
        Assert.Contains($"not in git: {named}. ", Assert.IsType<InvalidOperationException>(error).Message, StringComparison.Ordinal);
        Assert.Empty(await new RewriteOps(repo.Runner).ListBackupsAsync(repo.RepoPath));
    }

    private void CommitOnSide(string path)
    {
        _repo.Run("switch", "--quiet", "-c", "side");
        CommitFile(path, "theirs\n");
        _repo.Run("switch", "--quiet", "main");
    }

    private void CommitFile(string path, string content) => CommitFile(_repo, path, content);

    private static void CommitFile(TempRepo repo, string path, string content)
    {
        repo.WriteFile(path, content);
        repo.Run("add", "--force", "--", path);
        repo.Run("commit", "--quiet", "-m", $"Change {path}");
    }

    private void StopTracking(string path) => StopTracking(_repo, path);

    private static void StopTracking(TempRepo repo, string path)
    {
        repo.Run("rm", "--quiet", "--cached", "--", path);
        repo.Run("commit", "--quiet", "-m", "Stop tracking");
        repo.WriteFile(path, Mine);
    }

    private string Sha(string revision) => _repo.Run("rev-parse", revision).StandardOutput.Trim();
}
