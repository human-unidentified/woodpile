using Woodpile.App.ViewModels.Syntax;
using Woodpile.Tests.App.Highlighting;

namespace Woodpile.Tests.App.Syntax;

public sealed class SyntaxSideColorsTests(HighlightFixture fixture) : IClassFixture<HighlightFixture>
{
    [Fact]
    public void SpansFor_GivesColorsOnlyForTheSameText()
    {
        string[] lines = ["int a = 1;", "int b = 2;"];
        var side = new SyntaxSideColors(lines, fixture.Highlight("a.cs", lines), [], []);

        Assert.False(side.SpansFor(1, "int a = 1;").IsEmpty);
        // The diff keeps the carriage return of a file with CRLF in the repository.
        Assert.False(side.SpansFor(2, "int b = 2;\r").IsEmpty);
        Assert.True(side.SpansFor(1, "int a = 3;").IsEmpty);
        Assert.True(side.SpansFor(1, "int b = 2;").IsEmpty);
        Assert.True(side.SpansFor(3, "int a = 1;").IsEmpty);
        Assert.True(side.SpansFor(0, "int a = 1;").IsEmpty);
    }
}
