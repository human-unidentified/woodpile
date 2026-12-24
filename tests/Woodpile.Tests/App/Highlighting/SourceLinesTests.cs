using Woodpile.App.Highlighting;

namespace Woodpile.Tests.App.Highlighting;

public sealed class SourceLinesTests
{
    [Theory]
    [InlineData("", new string[0])]
    [InlineData("\n", new[] { "" })]
    [InlineData("a\nb\n", new[] { "a", "b" })]
    [InlineData("a\r\nb\r\n", new[] { "a", "b" })]
    [InlineData("a\nb", new[] { "a", "b" })]
    [InlineData("a\n\nb\n\n", new[] { "a", "", "b", "" })]
    [InlineData("a\rb\n", new[] { "a\rb" })]
    public void Split_CountsLinesAsGitDoes(string text, string[] lines) =>
        Assert.Equal(lines, SourceLines.Split(text));
}
