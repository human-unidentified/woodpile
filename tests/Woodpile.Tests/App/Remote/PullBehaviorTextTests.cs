using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class PullBehaviorTextTests
{
    [Theory]
    [InlineData("ff-only", PullBehavior.Default)]
    [InlineData("merge", PullBehavior.Merge)]
    [InlineData("rebase", PullBehavior.Rebase)]
    public void Parse_ReadsEveryStoredValue(string value, PullBehavior expected) =>
        Assert.Equal(expected, PullBehaviorText.Parse(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("squash")]
    public void Parse_UnknownOrEmpty_IsTheDefault(string? value) =>
        Assert.Equal(PullBehavior.Default, PullBehaviorText.Parse(value));

    [Theory]
    [InlineData("MERGE", PullBehavior.Merge)]
    [InlineData("ReBaSe", PullBehavior.Rebase)]
    public void Parse_IsCaseInsensitive(string value, PullBehavior expected) =>
        Assert.Equal(expected, PullBehaviorText.Parse(value));

    [Fact]
    public void UnknownValue_RoundTripsToTheDefaultSetting() =>
        Assert.Equal("ff-only", PullBehaviorText.ToSetting(PullBehaviorText.Parse("unknown")));

    [Theory]
    [InlineData(PullBehavior.Default, "ff-only")]
    [InlineData(PullBehavior.Merge, "merge")]
    [InlineData(PullBehavior.Rebase, "rebase")]
    public void RoundTrip_KeepsEveryValue(PullBehavior behavior, string stored)
    {
        Assert.Equal(stored, PullBehaviorText.ToSetting(behavior));
        Assert.Equal(behavior, PullBehaviorText.Parse(stored));
        Assert.Equal(stored, PullBehaviorText.ToSetting(PullBehaviorText.Parse(stored)));
    }
}
