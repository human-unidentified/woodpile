using Woodpile.App.ViewModels;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.App;

public sealed class PullModeTests
{
    [Theory]
    [InlineData(PullBehavior.Merge, false, PullStrategy.Merge)]
    [InlineData(PullBehavior.Merge, true, PullStrategy.Merge)]
    [InlineData(PullBehavior.Rebase, false, PullStrategy.Rebase)]
    [InlineData(PullBehavior.Rebase, true, PullStrategy.Rebase)]
    [InlineData(PullBehavior.Default, false, PullStrategy.FastForwardOnly)]
    [InlineData(PullBehavior.Default, true, PullStrategy.Rebase)]
    public void For_UsesTheRepositorySettingBeforeTheLastChoice(PullBehavior setting, bool lastWasRebase, PullStrategy expected) =>
        Assert.Equal(expected, PullMode.For(setting, lastWasRebase));
}
