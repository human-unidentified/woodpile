using Woodpile.App.Highlighting;
using Woodpile.App.ViewModels.Syntax;

namespace Woodpile.Tests.App.Syntax;

public sealed class SyntaxCacheTests
{
    [Fact]
    public void Find_GivesAPrefixOnlyWhenItIsLongEnough()
    {
        var cache = new SyntaxCache();
        cache.Add("id", "cs", Entry(lines: 10, whole: false));

        Assert.NotNull(cache.Find("id", "cs", 10));
        Assert.Null(cache.Find("id", "cs", 11));
        Assert.Null(cache.Find("id", "ts", 10));
        Assert.Null(cache.Find("other", "cs", 10));
    }

    [Fact]
    public void Find_GivesAWholeFileForAnyNumberOfLines()
    {
        var cache = new SyntaxCache();
        cache.Add("id", "cs", Entry(lines: 10, whole: true));

        Assert.NotNull(cache.Find("id", "cs", 1000));
    }

    [Fact]
    public void Add_OverTheLimit_DropsTheLeastRecentlyUsedFile()
    {
        // One entry of 10 lines is about 100 bytes.
        var cache = new SyntaxCache(maxBytes: 200);
        cache.Add("first", "cs", Entry(lines: 10, whole: true));
        cache.Add("second", "cs", Entry(lines: 10, whole: true));
        Assert.NotNull(cache.Find("first", "cs", 1));

        cache.Add("third", "cs", Entry(lines: 10, whole: true));

        Assert.NotNull(cache.Find("first", "cs", 1));
        Assert.Null(cache.Find("second", "cs", 1));
        Assert.NotNull(cache.Find("third", "cs", 1));
    }

    [Fact]
    public void Add_AFileOverTheWholeLimit_KeepsNothingOfIt()
    {
        var cache = new SyntaxCache(maxBytes: 200);
        cache.Add("small", "cs", Entry(lines: 10, whole: true));

        cache.Add("large", "cs", Entry(lines: 100, whole: true));

        Assert.Null(cache.Find("large", "cs", 1));
        Assert.NotNull(cache.Find("small", "cs", 1));
    }

    [Fact]
    public void Find_GivesNoColorsOfAPrefixOnlyForTheSameLength()
    {
        var cache = new SyntaxCache();
        cache.Add("id", "cs", new SyntaxCache.Entry(Colors: null, Lines: 10, WholeFile: false));

        Assert.NotNull(cache.Find("id", "cs", 10));
        Assert.Null(cache.Find("id", "cs", 9));
        Assert.Null(cache.Find("id", "cs", 11));
    }

    [Fact]
    public void Entry_CostsTheSameForLongLines_BecauseItKeepsNoText()
    {
        var cache = new SyntaxCache(maxBytes: 200);
        var lines = Enumerable.Repeat(new string('x', 10_000), 10).ToArray();

        cache.Add("id", "cs", new SyntaxCache.Entry(new SyntaxSideColors(lines, HighlightedFile.Plain, [], []), 10, WholeFile: true));

        Assert.NotNull(cache.Find("id", "cs", 10));
    }

    private static SyntaxCache.Entry Entry(int lines, bool whole) => new(
        new SyntaxSideColors(Enumerable.Repeat("0123456789", lines).ToArray(), HighlightedFile.Plain, [], []),
        lines,
        whole);
}
