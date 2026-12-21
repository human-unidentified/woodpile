using Woodpile.Platform.Tools;

namespace Woodpile.Tests.Platform;

public sealed class ToolArgumentsTests
{
    private static readonly Dictionary<string, string> Values = new()
    {
        ["$LOCAL"] = @"C:\Temp\my files\a.txt",
        ["$REMOTE"] = @"C:\Repo\b.txt",
        ["$BASE"] = "base.txt",
        ["$MERGED"] = "merged.txt",
    };

    [Fact]
    public void Expand_PathWithSpaces_StaysOneArgument()
    {
        var result = ToolArguments.Expand("$LOCAL $REMOTE", Values);

        Assert.Equal([@"C:\Temp\my files\a.txt", @"C:\Repo\b.txt"], result);
    }

    [Fact]
    public void Expand_QuotedWords_AreGroupedAndQuotesAreRemoved()
    {
        var result = ToolArguments.Expand("-dl \"Left side\" \"$LOCAL\" --out=$MERGED", Values);

        Assert.Equal(["-dl", "Left side", @"C:\Temp\my files\a.txt", "--out=merged.txt"], result);
    }

    [Fact]
    public void Expand_UnknownPlaceholderAndLoneDollar_AreKept()
    {
        var result = ToolArguments.Expand("$OTHER $ $LOCAL", Values);

        Assert.Equal(["$OTHER", "$", @"C:\Temp\my files\a.txt"], result);
    }

    [Fact]
    public void Expand_ValueThatContainsAPlaceholder_IsNotExpandedAgain()
    {
        var values = new Dictionary<string, string> { ["$LOCAL"] = "$REMOTE", ["$REMOTE"] = "x" };

        Assert.Equal(["$REMOTE"], ToolArguments.Expand("$LOCAL", values));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Expand_EmptyTemplate_GivesNoArguments(string? template)
    {
        Assert.Empty(ToolArguments.Expand(template, Values));
    }

    [Fact]
    public void Expand_EmptyQuotes_GiveOneEmptyArgument()
    {
        Assert.Equal([string.Empty], ToolArguments.Expand("\"\"", Values));
    }
}
