using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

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

    [Theory]
    [InlineData("src/a b.txt", "src/a b.txt")]
    [InlineData("файл.txt", "файл.txt")]
    [InlineData("a\"b.txt", "\"a\\\"b.txt\"")]
    [InlineData("a\\b.txt", "\"a\\\\b.txt\"")]
    [InlineData("a\tb.txt", "\"a\\tb.txt\"")]
    [InlineData("a\nb", "\"a\\nb\"")]
    [InlineData("a\rb", "\"a\\rb\"")]
    [InlineData("a\u0007b", "\"a\\ab\"")]
    [InlineData("a\u0001b", "\"a\\001b\"")]
    [InlineData("a\u007fb", "\"a\\177b\"")]
    [InlineData("файл\t1.txt", "\"файл\\t1.txt\"")]
    public void Quote_WritesCStyleQuotesLikeGit(string input, string expected)
    {
        Assert.Equal(expected, GitQuotedPath.Quote(input));
        Assert.Equal(input, GitQuotedPath.Unquote(GitQuotedPath.Quote(input)));
    }
}
