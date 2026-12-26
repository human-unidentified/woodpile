using Woodpile.Git.Model;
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

        SubmoduleInfo[] expected = listed ? [new(SubmodulePath, Head(SubmodulePath), SubmoduleState.Modified)] : [];
        Assert.Equal(expected, await _submodules.ReadLostHeadsAsync(_parent.RepoPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NestedCommit_IsListedWhenItOrItsParentMoves(bool parentMoves)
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

        var lost = await _submodules.ReadLostHeadsAsync(_parent.RepoPath);

        Assert.Equal(parentMoves ? [SubmodulePath, nested] : [nested], lost.Select(submodule => submodule.Path));
        Assert.Equal(Head(nested), lost[^1].Sha);
        await _submodules.UpdateAsync(_parent.RepoPath);
        Assert.All(lost, submodule => Assert.NotEqual(submodule.Sha, Head(submodule.Path)));
    }

    [Fact]
    public async Task SubmoduleThatIsNotInitialized_IsNotListed()
    {
        _parent.Run("submodule", "--quiet", "deinit", "--force", SubmodulePath);

        Assert.Empty(await _submodules.ReadLostHeadsAsync(_parent.RepoPath));
    }

    private void Commit(string path) =>
        _parent.Run("-C", path, "-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "--allow-empty", "-m", "Only here");

    private string Head(string path) => _parent.Run("-C", path, "rev-parse", "HEAD").StandardOutput.Trim();
}
