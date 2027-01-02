using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class BranchStatusTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public void Branch_ShowsNameUpstreamAndCountsInWords()
    {
        var status = BranchStatus.Create("feature/a", string.Empty, "origin/feature/a", 2, 1);

        Assert.Equal("feature/a", status.Label);
        Assert.Equal("feature/a\nUpstream: origin/feature/a\n2 commits to push, 1 commit to pull", status.Tooltip);
        Assert.Equal("Current branch feature/a, 2 commits to push, 1 commit to pull", status.AccessibleName);
    }

    [Fact]
    public void BranchWithoutUpstream_SaysSo()
    {
        var status = BranchStatus.Create("main", string.Empty, string.Empty, 0, 0);

        Assert.Equal("main\nNo upstream branch", status.Tooltip);
        Assert.Equal("Current branch main", status.AccessibleName);
    }

    [Theory]
    [InlineData(Sha, "0123456")]
    [InlineData("", "detached HEAD")]
    public void DetachedHead_ShowsShortSha(string headSha, string label)
    {
        var status = BranchStatus.Create(null, headSha, string.Empty, 0, 0);

        Assert.Equal(label, status.Label);
        Assert.StartsWith("Detached HEAD", status.Tooltip);
    }

    [Fact]
    public void BranchNamedLikeTheDetachedLabel_IsShownAsABranch()
    {
        var status = BranchStatus.Create("detached HEAD", Sha, "origin/main", 0, 0);

        Assert.Equal("detached HEAD", status.Label);
        Assert.Contains("Upstream: origin/main", status.Tooltip);
        Assert.DoesNotContain("No branch is checked out", status.Tooltip);
        Assert.Equal("Current branch detached HEAD", status.AccessibleName);
    }
}
