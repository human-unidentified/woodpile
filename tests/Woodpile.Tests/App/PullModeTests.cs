using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.App;

public sealed class PullModeTests
{
    [Theory]
    [InlineData("merge", false, PullStrategy.Merge)]
    [InlineData("merge", true, PullStrategy.Merge)]
    [InlineData("rebase", false, PullStrategy.Rebase)]
    [InlineData("rebase", true, PullStrategy.Rebase)]
    [InlineData("ff-only", false, PullStrategy.FastForwardOnly)]
    [InlineData("ff-only", true, PullStrategy.Rebase)]
    public void For_UsesTheRepositorySettingBeforeTheLastChoice(string setting, bool lastWasRebase, PullStrategy expected) =>
        Assert.Equal(expected, PullMode.For(setting, lastWasRebase));
}
