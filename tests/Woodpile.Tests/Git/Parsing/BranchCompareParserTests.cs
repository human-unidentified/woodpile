using Woodpile.Git.Model;
using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class BranchCompareParserTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";

    [Theory]
    [InlineData('<', BranchCompareMarker.Left)]
    [InlineData('>', BranchCompareMarker.Right)]
    [InlineData('=', BranchCompareMarker.Equivalent)]
    public void ParseRecord_ReadsTheMarkerAndCommit(char marker, BranchCompareMarker expected)
    {
        var record = $"{marker}\u001f{Sha}\u001fparent\u001fAuthor\u001fauthor@example.invalid\u001f1700000000\u001fSubject";

        var (parsedMarker, commit) = BranchCompareParser.ParseRecord(record);

        Assert.Equal(expected, parsedMarker);
        Assert.Equal(Sha, commit.Sha);
        Assert.Equal(["parent"], commit.Parents);
        Assert.Equal("Author", commit.AuthorName);
        Assert.Equal("author@example.invalid", commit.AuthorEmail);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), commit.AuthorDate);
        Assert.Equal("Subject", commit.Subject);
    }

    [Theory]
    [InlineData("")]
    [InlineData("x")]
    [InlineData("x not-a-separator")]
    [InlineData("x\u001fnot-enough-fields")]
    [InlineData("\n\u001f0123456789abcdef0123456789abcdef01234567\u001f\u001fAuthor\u001fauthor@example.invalid\u001f1700000000\u001fSubject")]
    public void ParseRecord_RejectsMalformedRecords(string record)
    {
        Assert.Throws<FormatException>(() => BranchCompareParser.ParseRecord(record));
    }
}
