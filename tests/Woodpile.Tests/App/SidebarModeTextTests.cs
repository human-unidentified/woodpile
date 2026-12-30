using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class SidebarModeTextTests
{
    [Theory]
    [InlineData("Pinned", SidebarMode.Pinned)]
    [InlineData("Collapsed", SidebarMode.Collapsed)]
    [InlineData("AutoHide", SidebarMode.AutoHide)]
    public void Parse_ReadsEveryStoredValue(string value, SidebarMode expected) =>
        Assert.Equal(expected, SidebarModeText.Parse(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Auto-hide")]
    public void Parse_UnknownOrEmpty_IsTheDefault(string? value) =>
        Assert.Equal(SidebarMode.Pinned, SidebarModeText.Parse(value));

    [Theory]
    [InlineData(SidebarMode.Pinned, "Pinned")]
    [InlineData(SidebarMode.Collapsed, "Collapsed")]
    [InlineData(SidebarMode.AutoHide, "AutoHide")]
    public void RoundTrip_KeepsEveryValue(SidebarMode mode, string stored)
    {
        Assert.Equal(stored, SidebarModeText.ToSetting(mode));
        Assert.Equal(mode, SidebarModeText.Parse(stored));
        Assert.Equal(stored, SidebarModeText.ToSetting(SidebarModeText.Parse(stored)));
    }
}
