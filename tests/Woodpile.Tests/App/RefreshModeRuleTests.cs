using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class RefreshModeRuleTests
{
    [Theory]
    [InlineData(true, false, false, RefreshMode.AtOnce)]
    [InlineData(false, false, false, RefreshMode.AtOnce)]
    [InlineData(true, false, true, RefreshMode.AtOnce)]
    [InlineData(true, true, false, RefreshMode.Slow)]
    [InlineData(false, true, false, RefreshMode.Paused)]
    [InlineData(true, true, true, RefreshMode.Paused)]
    [InlineData(false, true, true, RefreshMode.Paused)]
    public void For_DependsOnWhatTheUserSees(bool isActiveTab, bool isInBackground, bool isMinimized, RefreshMode expected) =>
        Assert.Equal(expected, RefreshModeRule.For(isActiveTab, isInBackground, isMinimized));
}
