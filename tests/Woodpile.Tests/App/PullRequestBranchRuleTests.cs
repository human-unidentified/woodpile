using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class PullRequestBranchRuleTests
{
    [Theory]
    [InlineData("main", "main", true)]
    [InlineData("feature/x", "main", false)]
    [InlineData("Main", "main", false)]
    public void IsBaseBranch_IsTrueOnlyForTheSameName(string branch, string baseBranch, bool expected)
    {
        Assert.Equal(expected, PullRequestBranchRule.IsBaseBranch(branch, baseBranch));
    }

    [Fact]
    public void BaseBranchHint_NamesTheBranch()
    {
        Assert.Equal(
            "\"main\" is the base branch. Choose another branch for the pull request.",
            PullRequestBranchRule.BaseBranchHint("main"));
    }

    [Fact]
    public void ResolveBaseBranch_UsesTheConfiguredName()
    {
        Assert.Equal("release", PullRequestBranchRule.ResolveBaseBranch(" release ", []));
    }

    [Fact]
    public void ResolveBaseBranch_PicksDevelopBeforeMain()
    {
        RefInfo[] refs =
        [
            new("main", RefKind.LocalBranch, "a"),
            new("develop", RefKind.LocalBranch, "b"),
        ];

        Assert.Equal("develop", PullRequestBranchRule.ResolveBaseBranch(null, refs));
    }

    [Fact]
    public void ResolveBaseBranch_FallsBackToMain()
    {
        Assert.Equal("main", PullRequestBranchRule.ResolveBaseBranch(null, []));
    }
}
