using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class LogParserTests
{
    [Fact]
    public void ParseCommit_DateBeyondDateTimeOffsetRange_ClampsToMaximum()
    {
        var record = $"{new string('a', 40)}\u001f\u001fAuthor\u001fauthor@example.invalid\u001f253402300800\u001fSubject";

        var commit = LogParser.ParseCommit(record);

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.MaxValue.ToUnixTimeSeconds()), commit.AuthorDate);
    }

    [Fact]
    public void ParseCommit_RejectsMalformedRecord()
    {
        Assert.Throws<FormatException>(() => LogParser.ParseCommit("not-enough-fields"));
    }
}
