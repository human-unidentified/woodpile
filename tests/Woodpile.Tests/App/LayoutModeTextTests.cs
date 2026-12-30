using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class LayoutModeTextTests
{
    [Theory]
    [InlineData("Bottom", LayoutMode.Bottom)]
    [InlineData("Right", LayoutMode.Right)]
    [InlineData("Off", LayoutMode.Off)]
    public void Parse_ReadsEveryStoredValue(string value, LayoutMode expected) =>
        Assert.Equal(expected, LayoutModeText.Parse(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Sideways")]
    public void Parse_UnknownOrEmpty_IsTheDefault(string? value) =>
        Assert.Equal(LayoutMode.Bottom, LayoutModeText.Parse(value));

    [Fact]
    public void Parse_IsCaseSensitive() =>
        Assert.Equal(LayoutMode.Bottom, LayoutModeText.Parse("right"));

    [Fact]
    public void UnknownValue_RoundTripsToTheDefaultSetting() =>
        Assert.Equal("Bottom", LayoutModeText.ToSetting(LayoutModeText.Parse("unknown")));

    [Theory]
    [InlineData(LayoutMode.Bottom, "Bottom")]
    [InlineData(LayoutMode.Right, "Right")]
    [InlineData(LayoutMode.Off, "Off")]
    public void RoundTrip_KeepsEveryValue(LayoutMode mode, string stored)
    {
        Assert.Equal(stored, LayoutModeText.ToSetting(mode));
        Assert.Equal(mode, LayoutModeText.Parse(stored));
        Assert.Equal(stored, LayoutModeText.ToSetting(LayoutModeText.Parse(stored)));
    }
}
