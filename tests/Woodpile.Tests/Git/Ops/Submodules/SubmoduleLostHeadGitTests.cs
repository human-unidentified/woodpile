using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;
using static Woodpile.Tests.Git.Ops.SubmoduleTestHelpers;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class SubmoduleLostHeadGitTests : IDisposable
{
    private readonly TempRepo _child = CreateChild();
    private readonly TempRepo _parent;
    private readonly SubmoduleOps _submodules;

    public SubmoduleLostHeadGitTests()
    {
        _parent = CreateParentWithSubmodule(_child);
        _submodules = new SubmoduleOps(_parent.Runner);
        _parent.Run("-C", SubmodulePath, "switch", "--quiet", "--detach");
    }

    public void Dispose()
    {
        _parent.Dispose();
        _child.Dispose();
    }

    [Theory]
    [InlineData("detached", true)]
    [InlineData("on a branch", false)]
    [InlineData("branch", false)]
    [InlineData("tag", false)]
    [InlineData("recorded", false)]
    [InlineData("remote", false)]
    public async Task CommitThatNoRefHas_IsListed(string state, bool listed)
    {
        if (state == "remote")
        {
            MoveSubmoduleToNewCommit(_parent, _child);
        }
        else
        {
            Commit(SubmodulePath);
        }

        switch (state)
        {
            case "on a branch":
                _parent.Run("-C", SubmodulePath, "switch", "--quiet", "-c", "kept");
                break;
            case "branch":
                _parent.Run("-C", SubmodulePath, "branch", "kept");
                break;
            case "tag":
                _parent.Run("-C", SubmodulePath, "tag", "kept");
                break;
            case "recorded":
                _parent.Run("add", SubmodulePath);
                break;
        }

        await AssertLostAsync(_parent.RepoPath, listed ? [(SubmodulePath, Head(SubmodulePath))] : []);
    }

    [Theory]
    [InlineData("no config section")]
    [InlineData("renamed")]
    [InlineData("missing folder")]
    [InlineData("deinit")]
    public async Task SubmoduleThatGitCallsUninitialized_IsListedWhenTheUpdateMovesIt(string state)
    {
        Commit(SubmodulePath);
        var head = Head(SubmodulePath);
        switch (state)
        {
            case "no config section":
                _parent.Run("config", "--remove-section", "submodule." + SubmodulePath);
                break;
            case "renamed":
                _parent.Run("config", "--remove-section", "submodule." + SubmodulePath);
                _parent.Run("config", "--file", ".gitmodules", "--rename-section", "submodule." + SubmodulePath, "submodule.renamed");
                break;
            case "missing folder":
                TestDirectory.Delete(Path.Combine(_parent.RepoPath, "libs", "child"));
                break;
            case "deinit":
                _parent.Run("submodule", "--quiet", "deinit", "--force", SubmodulePath);
                break;
        }

        await AssertLostAsync(_parent.RepoPath, (SubmodulePath, head));
        await _submodules.UpdateAsync(_parent.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEqual(head, Head(SubmodulePath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CommitThatTheParentPublished_IsNotListed(bool shallow)
    {
        using var holder = new TempRepo();
        var clone = ClonePublished(_child, _parent, holder, shallow);
        var submodule = Path.Combine(clone, "libs", "child");
        Assert.Empty(holder.Run("-C", submodule, "for-each-ref", "--contains", "HEAD").StandardOutput);
        _parent.Run("commit", "--quiet", "--allow-empty", "-m", "Next");
        MoveSubmoduleToNewCommit(_parent, _child);
        _parent.Commit("Move the submodule");
        holder.Run("-C", clone, "pull", "--quiet", "--no-recurse-submodules");
        Assert.StartsWith("+", holder.Run("-C", clone, "submodule", "status").StandardOutput);

        await AssertLostAsync(clone);
    }

    [Fact]
    public async Task GitmodulesThatOnlyHeadHas_StillNamesTheSubmodule()
    {
        Commit(SubmodulePath);
        _parent.Run("rm", "--quiet", "--cached", ".gitmodules");
        File.Delete(Path.Combine(_parent.RepoPath, ".gitmodules"));

        await AssertLostAsync(_parent.RepoPath, (SubmodulePath, Head(SubmodulePath)));
    }

    [Fact]
    public async Task IgnoreSubmodulesSetting_DoesNotHideThatTheParentPublishedACommit()
    {
        using var holder = new TempRepo();
        var clone = ClonePublished(_child, _parent, holder, shallow: true);
        _parent.Run("commit", "--quiet", "--allow-empty", "-m", "Next");
        MoveSubmoduleToNewCommit(_parent, _child);
        _parent.Commit("Move the submodule");
        holder.Run("-C", clone, "pull", "--quiet", "--no-recurse-submodules");
        holder.Run("-C", clone, "config", "diff.ignoreSubmodules", "all");

        await AssertLostAsync(clone);
    }

    [Fact]
    public async Task CommitThatOnlyALocalBranchOfTheParentHas_IsListed()
    {
        Commit(SubmodulePath);
        _parent.Run("switch", "--quiet", "-c", "local");
        _parent.Commit("Move the submodule");
        _parent.Run("switch", "--quiet", "main");

        await AssertLostAsync(_parent.RepoPath, (SubmodulePath, Head(SubmodulePath)));
    }

    [Fact]
    public async Task HeadThatGitCannotRead_DoesNotStopTheCheck()
    {
        Commit(SubmodulePath);
        var head = Head(SubmodulePath);
        var link = Path.Combine(_parent.RepoPath, "libs", "child", ".git");
        // On Windows git hides the file, and a write to a hidden file fails.
        File.Delete(link);
        File.WriteAllText(link, "gitdir: ../../.git/modules/gone\n");

        await AssertLostAsync(_parent.RepoPath, (SubmodulePath, head));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task NestedCommit_IsListedWhenItOrItsParentMoves(bool parentMoves, bool missingFolder)
    {
        using var grandchild = CreateChild();
        _child.Run("submodule", "--quiet", "add", grandchild.RepoPath, "nested");
        _child.Commit("Add nested");
        MoveSubmoduleToNewCommit(_parent, _child);
        _parent.Run("commit", "--quiet", "-am", "Move the submodule");
        _parent.Run("submodule", "--quiet", "update", "--init", "--recursive");
        const string nested = SubmodulePath + "/nested";
        _parent.Run("-C", nested, "switch", "--quiet", "--detach");
        Commit(nested);
        if (parentMoves)
        {
            // The nested submodule is at the commit that its parent has, but an update of the parent changes that.
            _parent.Run("-C", SubmodulePath, "add", "nested");
            Commit(SubmodulePath);
        }

        (string Path, string Sha)[] expected = parentMoves
            ? [(SubmodulePath, Head(SubmodulePath)), (nested, Head(nested))]
            : [(nested, Head(nested))];
        if (missingFolder)
        {
            TestDirectory.Delete(Path.Combine(_parent.RepoPath, "libs", "child"));
        }

        await AssertLostAsync(_parent.RepoPath, expected);
        await _submodules.UpdateAsync(_parent.RepoPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.All(expected, submodule => Assert.NotEqual(submodule.Sha, Head(submodule.Path)));
    }

    [Fact]
    public async Task SubmoduleThatIsNotInitialized_IsNotListed()
    {
        _parent.Run("submodule", "--quiet", "deinit", "--force", SubmodulePath);

        Assert.Empty(await _submodules.ReadLostHeadsAsync(_parent.RepoPath, TestContext.Current.CancellationToken));
    }

    private async Task AssertLostAsync(string repoPath, params (string Path, string Sha)[] expected) =>
        Assert.Equal(expected, (await _submodules.ReadLostHeadsAsync(repoPath)).Select(submodule => (submodule.Path, submodule.Sha)));

    private void Commit(string path) =>
        _parent.Run("-C", path, "-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "--allow-empty", "-m", "Only here");

    private string Head(string path) => _parent.Run("-C", path, "rev-parse", "HEAD").StandardOutput.Trim();
}
