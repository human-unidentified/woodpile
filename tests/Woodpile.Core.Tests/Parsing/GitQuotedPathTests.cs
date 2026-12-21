using Woodpile.Core.Parsing;

namespace Woodpile.Core.Tests.Parsing;

public sealed class GitQuotedPathTests
{
    [Theory]
    [InlineData("src/a b.txt", "src/a b.txt")]
    [InlineData("\"a\\\"b.txt\"", "a\"b.txt")]
    [InlineData("\"a\\\\b.txt\"", "a\\b.txt")]
    [InlineData("\"a\\tb.txt\"", "a\tb.txt")]
    [InlineData("\"a\\nb\"", "a\nb")]
    [InlineData("\"\\320\\264\\320\\260\"", "да")]
    [InlineData("\"Файл \\\"1\\\".txt\"", "Файл \"1\".txt")]
    [InlineData("\"\"", "")]
    [InlineData("\"", "\"")]
    public void Unquote_DecodesCStyleQuotes(string input, string expected)
    {
        Assert.Equal(expected, GitQuotedPath.Unquote(input));
    }
}
