using Woodpile.Core.Parsing;

namespace Woodpile.Core.Tests.Parsing;

public sealed class StashParserTests
{
    [Fact]
    public void ParseList_ParsesRefMessageAndTimestamp()
    {
        var output =
            "stash@{0}\u001fWIP on main: 1234567 Base\u001f1700000000\u001f1111111111111111111111111111111111111111\0" +
            "stash@{1}\u001fCustom message \u00ab\u0442\u0435\u0441\u0442\u00bb\u001f1690000000\u001f2222222222222222222222222222222222222222\0";

        var entries = StashParser.ParseList(output);

        Assert.Equal(2, entries.Count);
        Assert.Equal("stash@{0}", entries[0].RefName);
        Assert.Equal("WIP on main: 1234567 Base", entries[0].Message);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000), entries[0].CreatedAt);
        Assert.Equal("1111111111111111111111111111111111111111", entries[0].Sha);
        Assert.Equal("stash@{1}: Custom message \u00ab\u0442\u0435\u0441\u0442\u00bb", entries[1].Display);
        Assert.Equal("2222222222222222222222222222222222222222", entries[1].Sha);
    }

    [Fact]
    public void ParseList_EmptyOutput_ReturnsEmptyList()
    {
        Assert.Empty(StashParser.ParseList(string.Empty));
    }

    [Fact]
    public void ParseList_TimestampBeyondDateTimeOffsetRange_ClampsToMaximum()
    {
        var output = "stash@{0}\u001fFuture stash\u001f253402300800\u001f1111111111111111111111111111111111111111\0";

        var entries = StashParser.ParseList(output);

        var entry = Assert.Single(entries);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.MaxValue.ToUnixTimeSeconds()), entry.CreatedAt);
    }
}
