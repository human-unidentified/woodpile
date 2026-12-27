using Woodpile.App.ViewModels.Syntax;
using Woodpile.Tests.App.Highlighting;

namespace Woodpile.Tests.App.Syntax;

public sealed class SyntaxSideColorsTests(HighlightFixture fixture) : IClassFixture<HighlightFixture>
{
    [Fact]
    public void SpansFor_GivesColorsOnlyForTheSameText()
    {
        string[] lines = ["int a = 1;", "int b = 2;"];
        var side = new SyntaxSideColors(lines, fixture.Highlight("a.cs", lines));

        Assert.False(side.SpansFor(1, "int a = 1;").IsEmpty);
        // The diff keeps the carriage return of a file with CRLF in the repository.
        Assert.False(side.SpansFor(2, "int b = 2;\r").IsEmpty);
        Assert.True(side.SpansFor(1, "int a = 3;").IsEmpty);
        Assert.True(side.SpansFor(1, "int b = 2;").IsEmpty);
        Assert.True(side.SpansFor(3, "int a = 1;").IsEmpty);
        Assert.True(side.SpansFor(0, "int a = 1;").IsEmpty);
    }

    [Fact]
    public void SpansFor_MatchesALineThatKeepsItsCarriageReturn()
    {
        string[] lines = ["int a = 1;\r", "int b = 2;"];
        var side = new SyntaxSideColors(lines, fixture.Highlight("a.cs", lines));

        // Contents and a diff row of a file with CR before CRLF: one CR is content.
        Assert.False(side.SpansFor(1, "int a = 1;\r").IsEmpty);
        Assert.Equal(0, side.SpansFor(1, "int a = 1;\r")[0].Start);
        // A diff row keeps one more CR for CRLF.
        Assert.False(side.SpansFor(1, "int a = 1;\r\r").IsEmpty);
        // Missing or changed content is still not colored.
        Assert.True(side.SpansFor(1, "int a = 1;").IsEmpty);
        Assert.True(side.SpansFor(1, "int a = 2;\r").IsEmpty);
        Assert.False(side.SpansFor(2, "int b = 2;").IsEmpty);
    }

    [Fact]
    public void SpansFor_MatchesBomLineWithoutBomAndWithCarriageReturn()
    {
        string[] lines = ["\uFEFFint a = 1;\r"];
        var side = new SyntaxSideColors(lines, fixture.Highlight("a.cs", lines));

        Assert.False(side.SpansFor(1, "int a = 1;\r").IsEmpty);
        Assert.Equal(0, side.SpansFor(1, "int a = 1;\r")[0].Start);
        Assert.False(side.SpansFor(1, "\uFEFFint a = 1;\r").IsEmpty);
        Assert.True(side.SpansFor(1, "int a = 2;\r").IsEmpty);
    }
}
