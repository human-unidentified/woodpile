using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class HeadStateTests
{
    [Fact]
    public void Detached_HasNoBranchAndShowsTheDetachedLabel()
    {
        var head = HeadState.Detached;

        Assert.True(head.IsDetached);
        Assert.Null(head.Branch);
        Assert.Equal("detached HEAD", head.DisplayName);
    }

    [Theory]
    [InlineData("main")]
    [InlineData("feature/a")]
    [InlineData("detached HEAD")]
    public void Branch_HasItsNameAndIsNotDetached(string branch)
    {
        var head = new HeadState(branch);

        Assert.False(head.IsDetached);
        Assert.Equal(branch, head.Branch);
        Assert.Equal(branch, head.DisplayName);
    }

    [Theory]
    [InlineData("main", true)]
    [InlineData("detached HEAD", true)]
    [InlineData(null, false)]
    public void PullRebaseAndReset_AreAvailableOnlyOnABranch(string? branch, bool available)
    {
        Assert.Equal(available, !new HeadState(branch).IsDetached);
    }
}
