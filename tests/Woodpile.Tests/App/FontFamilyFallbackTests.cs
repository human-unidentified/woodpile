using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class FontFamilyFallbackTests
{
    [Fact]
    public void Resolve_usesTheFirstChainWhenItHasAnAvailableFont()
    {
        var result = FontFamilyFallback.Resolve(
            "Cascadia Mono, Consolas",
            "Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono",
            name => name == "Consolas");

        Assert.Equal("Cascadia Mono, Consolas", result);
    }

    [Fact]
    public void Resolve_fallsBackToTheDefaultChainWhenNoRequestedFontLoads()
    {
        var result = FontFamilyFallback.Resolve(
            "Cascadia Mono",
            "Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono",
            name => name == "DejaVu Sans Mono");

        Assert.Equal("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono", result);
    }

    [Fact]
    public void Resolve_returnsEmptyWhenNoFontLoads()
    {
        var result = FontFamilyFallback.Resolve(
            "Cascadia Mono",
            "Cascadia Mono, Consolas",
            _ => false);

        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void Split_trimsQuotesAndRemovesEmptyAndDuplicateNames()
    {
        var names = FontFamilyFallback.Split(" 'Cascadia Mono' , , Consolas, cascadia mono ");

        Assert.Equal(["Cascadia Mono", "Consolas"], names);
    }
}
