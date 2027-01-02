using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class PullTargetTests
{
    [Theory]
    [InlineData("origin/main", "topic", "main")]
    [InlineData("origin/main", "feature", "main")]
    [InlineData("", "feature", "feature")]
    [InlineData("fork/main", "feature", "feature")]
    [InlineData("origin/deleted", "feature", "feature")]
    [InlineData("origin/deleted", "deleted", null)]
    [InlineData("", "topic", null)]
    public void DefaultBranch_NeverGuessesAnotherBranch(string upstream, string localBranch, string? expected) =>
        Assert.Equal(expected, PullTarget.DefaultBranch(["another", "feature", "main"], "origin", upstream, localBranch));
}
