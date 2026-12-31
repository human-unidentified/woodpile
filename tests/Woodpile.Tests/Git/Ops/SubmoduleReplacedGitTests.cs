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
    private void ReplaceSubmoduleOnSide()
    {
        var file = _repo.Run("rev-parse", "HEAD:file.txt").StandardOutput.Trim();
        _repo.Run("update-index", "--cacheinfo", $"100644,{file},{SubmodulePath}");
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
