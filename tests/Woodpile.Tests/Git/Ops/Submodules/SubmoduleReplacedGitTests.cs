using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.RewriteTestHelpers;
using static Woodpile.Tests.Git.Ops.SubmoduleTestHelpers;

namespace Woodpile.Tests.Git.Ops;

/// <summary>git deletes the folder of a submodule, with all edits in it, when it writes a file in its place.</summary>
[Trait("Category", "Integration")]
public sealed class SubmoduleReplacedGitTests : IDisposable
{
    private const string Mine = "mine\n";

    private readonly TempRepo _child = CreateChild();
    private readonly TempRepo _repo = new();

    public void Dispose()
    {
        _repo.Dispose();
        _child.Dispose();
    }

    [Theory]
    [InlineData("fast-forward")]
    [InlineData("merge")]
    [InlineData("rebase")]
    [InlineData("cherry-pick")]
    public async Task IncomingFile_InPlaceOfASubmodule_Refuses(string operation)
    {
        CommitFile("file.txt");
        CommitSubmodule();
        ReplaceSubmoduleOnSide();
        if (operation != "fast-forward")
        {
            CommitFile("own.txt");
        }

        var merges = new MergeOps(_repo.Runner);

        await AssertRefusedAsync(() => operation switch
        {
            "rebase" => merges.RebaseAsync(_repo.RepoPath, "side"),
            "cherry-pick" => merges.CherryPickAsync(_repo.RepoPath, _repo.Run("rev-parse", "side").StandardOutput.Trim()),
            _ => merges.MergeAsync(_repo.RepoPath, "side"),
        });
    }

    [Theory]
    [InlineData("checkout")]
    [InlineData("new branch")]
    [InlineData("remote as local")]
    [InlineData("detached")]
    [InlineData("stash apply")]
    [InlineData("stash pop")]
    public async Task SwitchOrStash_ToAFileInPlaceOfASubmodule_Refuses(string way)
    {
        CommitFile("file.txt");
        CommitSubmodule();
        ReplaceSubmoduleOnSide();

        await AssertRefusedAsync(() => RunAsync(way));
    }

    [Theory]
    [InlineData("edit", SubmodulePath)]
    [InlineData("untracked", SubmodulePath)]
    [InlineData("ignored", SubmodulePath)]
    [InlineData("ignored in nested", SubmodulePath)]
    [InlineData("assume-unchanged", SubmodulePath)]
    [InlineData("own git folder", SubmodulePath)]
    [InlineData("unreadable", SubmodulePath)]
    [InlineData("untracked", "libs")]
    public async Task Switch_SubmoduleWithSomethingToLose_Refuses(string loss, string file)
    {
        CommitFile("file.txt");
        CommitSubmodule();
        ReplaceSubmoduleOnSide(file);
        AddLoss(loss);

        var error = await Record.ExceptionAsync(() => RunAsync("checkout"));

        Assert.True(Directory.Exists(Path.Combine(_repo.RepoPath, SubmodulePath)), "The submodule folder is gone.");
        Assert.Contains(SubmodulePath + "/", Assert.IsType<InvalidOperationException>(error).Message);
    }

    [Theory]
    [InlineData("libs/CHILD")]
    [InlineData("LIBS/child")]
    [InlineData("LIBS")]
    public async Task Switch_FileWithAnotherLetterCase_RefusesWhenGitIgnoresCase(string file)
    {
        CommitFile("file.txt");
        CommitSubmodule();
        ReplaceSubmoduleOnSide(file);
        AddLoss("untracked");
        var reader = new SubmoduleFolderReader(_repo.Runner);

        _repo.Run("config", "core.ignorecase", "false");
        var lost = await reader.ReadLostAsync(_repo.RepoPath, "side", CancellationToken.None);
        Assert.Equal(OperatingSystem.IsWindows() ? [SubmodulePath] : [], lost);

        _repo.Run("config", "core.ignorecase", "true");
        await AssertRefusedAsync(() => RunAsync("checkout"));
    }

    [NeedsTheory(MachineAbility.IgnoreCaseInPath)]
    [InlineData("merge", "libs/CHILD")]
    [InlineData("merge", "LIBS")]
    [InlineData("rebase", "libs/CHILD")]
    [InlineData("rebase", "LIBS")]
    [InlineData("cherry-pick", "libs/CHILD")]
    [InlineData("cherry-pick", "LIBS")]
    [InlineData("stash apply", "libs/CHILD")]
    [InlineData("stash apply", "LIBS")]
    public async Task IncomingFile_WithAnotherLetterCase_Refuses(string way, string file)
    {
        CommitFile("file.txt");
        CommitSubmodule();
        ReplaceSubmoduleOnSide(file);
        CommitFile("own.txt");

        await AssertRefusedAsync(() => RunAsync(way));
    }

    [Theory]
    [InlineData("checkout", SubmodulePath)]
    [InlineData("checkout", "libs")]
    [InlineData("detached", SubmodulePath)]
    [InlineData("merge", SubmodulePath)]
    [InlineData("merge", "libs")]
    [InlineData("stash apply", SubmodulePath)]
    public async Task CleanSubmodule_IsReplaced(string way, string file)
    {
        CommitFile("file.txt");
        CommitSubmodule();
        ReplaceSubmoduleOnSide(file);

        await RunAsync(way);

        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, file)));
        Assert.True(Directory.Exists(Path.Combine(_repo.RepoPath, ".git", "modules", SubmodulePath)));
    }

    [Fact]
    public async Task Switch_ToACommitWithoutTheSubmodule_KeepsItsFiles()
    {
        CommitFile("file.txt");
        _repo.Run("branch", "side");
        CommitSubmodule();
        AddLoss("untracked");

        await RunAsync("checkout");

        Assert.Equal(Mine, File.ReadAllText(Path.Combine(_repo.RepoPath, SubmodulePath, "new.txt")));
    }

    [Fact]
    public async Task HistoryEdit_BeforeTheFileBecameASubmodule_Refuses()
    {
        CommitFile(SubmodulePath);
        CommitFile("other.txt");
        var target = Head(_repo);
        _repo.Run("rm", "--quiet", SubmodulePath);
        CommitSubmodule();

        await AssertRefusedAsync(() =>
            new RewriteOps(_repo.Runner).RewordAsync(_repo.RepoPath, target, "New message", AppExecutableLocator.Locate()));
    }

    [Theory]
    [InlineData("revert")]
    [InlineData("pull ff")]
    [InlineData("pull merge")]
    [InlineData("pull rebase")]
    [InlineData("abort")]
    public async Task OtherCommands_WithAFileInPlaceOfASubmodule_KeepLocalFiles(string way)
    {
        var merges = new MergeOps(_repo.Runner);
        CommitFile("file.txt");
        switch (way)
        {
            case "revert":
                CommitFile(SubmodulePath);
                _repo.Run("rm", "--quiet", SubmodulePath);
                CommitSubmodule();
                await AssertRefusedAsync(() => merges.RevertAsync(_repo.RepoPath, Head(_repo)));
                break;

            case "abort":
                CommitFile(SubmodulePath);
                _repo.Run("switch", "--quiet", "-c", "side");
                _repo.Run("rm", "--quiet", SubmodulePath);
                _repo.WriteFile("file.txt", "side\n");
                CommitSubmodule();
                _repo.Run("switch", "--quiet", "main");
                _repo.WriteFile("file.txt", "main\n");
                _repo.Commit("Main");
                await merges.MergeAsync(_repo.RepoPath, "side", cancellationToken: TestContext.Current.CancellationToken);
                _repo.Run("submodule", "--quiet", "update", "--init");
                await AssertRefusedAsync(() => merges.AbortAsync(_repo.RepoPath, RepoState.Merging));
                break;

            default:
                CommitSubmodule();
                ReplaceSubmoduleOnSide();
                _repo.Run("config", "branch.main.remote", ".");
                _repo.Run("config", "branch.main.merge", "refs/heads/side");
                if (way != "pull ff")
                {
                    CommitFile("own.txt");
                }

                await AssertRefusedAsync(() => new RemoteOps(_repo.Runner).PullWithOptionsAsync(
                    _repo.RepoPath, new PullOptions(Rebase: way == "pull rebase")));
                break;
        }
    }

    private async Task RunAsync(string way)
    {
        var branches = new BranchOps(_repo.Runner);
        var merges = new MergeOps(_repo.Runner);
        switch (way)
        {
            case "checkout":
                await branches.CheckoutAsync(_repo.RepoPath, "side");
                break;
            case "new branch":
                await branches.CreateAndCheckoutAsync(_repo.RepoPath, "new", "side");
                break;
            case "remote as local":
                await branches.CheckoutRemoteAsLocalAsync(_repo.RepoPath, "new", "side", track: false);
                break;
            case "detached":
                await merges.CheckoutDetachedAsync(_repo.RepoPath, _repo.Run("rev-parse", "side").StandardOutput.Trim());
                break;
            case "merge":
                await merges.MergeAsync(_repo.RepoPath, "side");
                break;
            case "rebase":
                await merges.RebaseAsync(_repo.RepoPath, "side");
                break;
            case "cherry-pick":
                await merges.CherryPickAsync(_repo.RepoPath, _repo.Run("rev-parse", "side").StandardOutput.Trim());
                break;
            default:
                var index = _repo.Run("commit-tree", "HEAD^{tree}", "-p", "HEAD", "-m", "Index").StandardOutput.Trim();
                var stash = _repo.Run("commit-tree", "side^{tree}", "-p", "HEAD", "-p", index, "-m", "Stash").StandardOutput.Trim();
                _repo.Run("stash", "store", "-m", "Stash", stash);
                var stashes = new StashOps(_repo.Runner);
                await (way == "stash pop"
                    ? stashes.PopAsync(_repo.RepoPath, "stash@{0}")
                    : stashes.ApplyAsync(_repo.RepoPath, "stash@{0}"));
                break;
        }
    }

    private void AddLoss(string loss)
    {
        var folder = Path.Combine(_repo.RepoPath, SubmodulePath);
        switch (loss)
        {
            case "edit":
                _repo.WriteFile(SubmodulePath + "/child.txt", Mine);
                break;
            case "untracked":
                _repo.WriteFile(SubmodulePath + "/new.txt", Mine);
                break;
            case "ignored":
                IgnoreLogs(SubmodulePath);
                _repo.WriteFile(SubmodulePath + "/own.log", Mine);
                break;
            case "ignored in nested":
                _repo.Run("-C", SubmodulePath, "submodule", "--quiet", "add", _child.RepoPath, "nested");
                _repo.Run("-C", SubmodulePath, "-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "-m", "Add nested");
                IgnoreLogs(SubmodulePath + "/nested");
                _repo.WriteFile(SubmodulePath + "/nested/own.log", Mine);
                Assert.Empty(_repo.Run("-C", SubmodulePath, "status", "--porcelain", "--ignored").StandardOutput);
                break;
            case "assume-unchanged":
                _repo.Run("-C", SubmodulePath, "update-index", "--assume-unchanged", "child.txt");
                _repo.WriteFile(SubmodulePath + "/child.txt", Mine);
                break;
            case "own git folder":
                File.Delete(Path.Combine(folder, ".git"));
                Directory.Move(Path.Combine(_repo.RepoPath, ".git", "modules", SubmodulePath), Path.Combine(folder, ".git"));
                break;
            case "unreadable":
                // Windows does not write over a hidden file.
                File.Delete(Path.Combine(folder, ".git"));
                File.WriteAllText(Path.Combine(folder, ".git"), "gitdir: ../nowhere\n");
                break;
        }
    }

    private void IgnoreLogs(string submodule)
    {
        var exclude = _repo.Run("-C", submodule, "rev-parse", "--path-format=absolute", "--git-path", "info/exclude").StandardOutput.Trim();
        Directory.CreateDirectory(Path.GetDirectoryName(exclude)!);
        File.AppendAllText(exclude, "*.log\n");
    }

    private void CommitFile(string path)
    {
        _repo.WriteFile(path, "text\n");
        _repo.Commit($"Add {path}");
    }

    private void CommitSubmodule()
    {
        _repo.Run("submodule", "--quiet", "add", _child.RepoPath, SubmodulePath);
        _repo.Commit("Add submodule");
    }

    // Only the index changes, so the folder of the submodule stays.
    private void ReplaceSubmoduleOnSide(string path = SubmodulePath)
    {
        var file = _repo.Run("rev-parse", "HEAD:file.txt").StandardOutput.Trim();
        _repo.Run("update-index", "--force-remove", SubmodulePath);
        _repo.Run("update-index", "--add", "--cacheinfo", $"100644,{file},{path}");
        var tree = _repo.Run("write-tree").StandardOutput.Trim();
        var commit = _repo.Run("commit-tree", tree, "-p", "HEAD", "-m", "Replace submodule").StandardOutput.Trim();
        _repo.Run("branch", "side", commit);
        _repo.Run("reset", "--quiet");
    }

    private async Task AssertRefusedAsync(Func<Task> operation)
    {
        _repo.WriteFile(SubmodulePath + "/child.txt", Mine);
        _repo.WriteFile(SubmodulePath + "/new.txt", Mine);
        var head = Head(_repo);

        var error = await Record.ExceptionAsync(operation);

        Assert.True(File.Exists(Path.Combine(_repo.RepoPath, SubmodulePath, "new.txt")), "The submodule folder is gone.");
        Assert.Equal(Mine, File.ReadAllText(Path.Combine(_repo.RepoPath, SubmodulePath, "child.txt")));
        Assert.Contains(SubmodulePath + "/", Assert.IsType<InvalidOperationException>(error).Message);
        Assert.Equal(head, Head(_repo));
    }
}
