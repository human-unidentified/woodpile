using Woodpile.Git.Model;
using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class BlameParserTests
{
    private const string ShaA = "345758abc34404763cc7fb2e5229b68120d63a81";
    private const string ShaB = "30b925051d1cf796f71de4be1e88d8d15ece628c";
    private const string Zeros = "0000000000000000000000000000000000000000";

    private static readonly string[] Incremental =
    [
        $"{Zeros} 5 5 1",
        "author Not Committed Yet",
        "author-mail <not.committed.yet>",
        "author-time 1797859665",
        "author-tz +0100",
        "committer Not Committed Yet",
        "committer-mail <not.committed.yet>",
        "committer-time 1797859665",
        "committer-tz +0100",
        "summary Version of a b.txt from a b.txt",
        $"previous {ShaB} a b.txt",
        "filename a b.txt",
        $"{ShaB} 2 2 1",
        "author Dana Reed",
        "author-mail <dana@example.com>",
        "author-time 1700000000",
        "author-tz -0530",
        "committer Dana Reed",
        "committer-mail <dana@example.com>",
        "committer-time 1700000000",
        "committer-tz -0530",
        "summary second",
        $"previous {ShaA} a b.txt",
        "filename a b.txt",
        $"{ShaB} 4 4 1",
        $"previous {ShaA} a b.txt",
        "filename a b.txt",
        $"{ShaA} 1 1 1",
        "author Ivan Petrov",
        "author-mail <ivan@example.com>",
        "author-time 1600000000",
        "author-tz +0300",
        "summary first",
        "boundary",
        "filename a b.txt",
        $"{ShaA} 3 3 1",
        "filename a b.txt",
    ];

    private static List<BlameEntry> ParseIncremental(IEnumerable<string> lines)
    {
        var parser = new BlameParser();
        return lines.Select(parser.FeedIncremental).OfType<BlameEntry>().ToList();
    }

    [Fact]
    public void ParseIncremental_EmptyOutput_ReturnsNoEntries()
    {
        Assert.Empty(ParseIncremental([]));
        Assert.Empty(ParseIncremental([string.Empty]));
    }

    [Fact]
    public void ParseIncremental_ReadsEntriesInOutputOrder()
    {
        var entries = ParseIncremental(Incremental);

        Assert.Equal([5, 2, 4, 1, 3], entries.Select(e => e.FinalLine));
        Assert.All(entries, e => Assert.Equal(1, e.LineCount));
    }

    [Fact]
    public void ParseIncremental_ReadsCommitTags()
    {
        var entries = ParseIncremental(Incremental);

        var second = entries[1].Commit;
        Assert.Equal(ShaB, second.Sha);
        Assert.Equal("Dana Reed", second.AuthorName);
        Assert.Equal("dana@example.com", second.AuthorMail);
        Assert.Equal("second", second.Summary);
        Assert.Equal(ShaA, second.PreviousSha);
        Assert.Equal("a b.txt", second.PreviousPath);
        Assert.Equal("a b.txt", second.Path);
        Assert.False(second.IsBoundary);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000), second.AuthorTime);
        Assert.Equal(TimeSpan.FromMinutes(-330), second.AuthorTime.Offset);
    }

    [Fact]
    public void ParseIncremental_ReusesCommitForLaterEntries()
    {
        var entries = ParseIncremental(Incremental);

        Assert.Same(entries[1].Commit, entries[2].Commit);
        Assert.Same(entries[3].Commit, entries[4].Commit);
        Assert.Equal("Ivan Petrov", entries[4].Commit.AuthorName);
    }

    [Fact]
    public void ParseIncremental_MarksBoundaryCommitWithoutPrevious()
    {
        var root = ParseIncremental(Incremental)[3].Commit;

        Assert.True(root.IsBoundary);
        Assert.Null(root.PreviousSha);
        Assert.Null(root.PreviousPath);
    }

    [Fact]
    public void ParseIncremental_ZeroShaIsUncommitted()
    {
        var entries = ParseIncremental(Incremental);

        Assert.True(entries[0].Commit.IsUncommitted);
        Assert.All(entries.Skip(1), e => Assert.False(e.Commit.IsUncommitted));
    }

    [Fact]
    public void ParseIncremental_SkipsUnknownTags()
    {
        var entries = ParseIncremental(
        [
            $"{ShaA} 1 1 2",
            "author A",
            "future-tag some value",
            "ignored",
            "summary s",
            "filename f.txt",
        ]);

        var entry = Assert.Single(entries);
        Assert.Equal(2, entry.LineCount);
        Assert.Equal("A", entry.Commit.AuthorName);
        Assert.Equal("s", entry.Commit.Summary);
    }

    [Fact]
    public void ParseIncremental_GroupSplitInTwoEntries_KeepsBothRuns()
    {
        var entries = ParseIncremental(
        [
            $"{ShaA} 10 3 2",
            "author A",
            "summary s",
            "filename f.txt",
            $"{ShaA} 20 5 4",
            "filename f.txt",
        ]);

        Assert.Equal(2, entries.Count);
        Assert.Equal((10, 3, 2), (entries[0].SourceLine, entries[0].FinalLine, entries[0].LineCount));
        Assert.Equal((20, 5, 4), (entries[1].SourceLine, entries[1].FinalLine, entries[1].LineCount));
        Assert.Same(entries[0].Commit, entries[1].Commit);
    }

    [Theory]
    [InlineData("filename src/папка/файл с пробелом.cs", "src/папка/файл с пробелом.cs")]
    [InlineData("filename \"a\\\"b.txt\"", "a\"b.txt")]
    [InlineData("filename \"\\320\\264.txt\"", "д.txt")]
    public void ParseIncremental_DecodesPaths(string filenameLine, string expected)
    {
        var entries = ParseIncremental(
        [
            $"{ShaA} 1 1 1",
            "author A",
            $"previous {ShaB} {filenameLine["filename ".Length..]}",
            filenameLine,
        ]);

        var commit = Assert.Single(entries).Commit;
        Assert.Equal(expected, commit.Path);
        Assert.Equal(expected, commit.PreviousPath);
    }

    [Fact]
    public void ParseIncremental_AcceptsCarriageReturnAtLineEnd()
    {
        var entries = ParseIncremental(Incremental.Select(l => l + "\r"));

        Assert.Equal(5, entries.Count);
        Assert.Equal("a b.txt", entries[0].Commit.Path);
    }

    [Fact]
    public void FeedIncremental_ReturnsEntryOnlyAtFilenameLine()
    {
        var parser = new BlameParser();

        Assert.Null(parser.FeedIncremental($"{ShaA} 1 1 1"));
        Assert.Null(parser.FeedIncremental("author A"));
        Assert.NotNull(parser.FeedIncremental("filename f.txt"));
    }

    [Fact]
    public void ParseIncremental_Sha256Header_IsAccepted()
    {
        var sha = new string('a', 64);

        var entries = ParseIncremental([$"{sha} 1 1 1", "author A", "filename f.txt"]);

        Assert.Equal(sha, Assert.Single(entries).Commit.Sha);
    }

    [Fact]
    public void ParsePorcelain_ReadsEntriesAndText()
    {
        var result = BlameParser.ParsePorcelain(
        [
            $"{ShaA} 1 1 2",
            "author Ivan Petrov",
            "author-mail <ivan@example.com>",
            "author-time 1600000000",
            "author-tz +0300",
            "summary first",
            "boundary",
            "filename a b.txt",
            "\tone",
            $"{ShaA} 2 2",
            "\ttwo",
            $"{ShaB} 3 3 1",
            "author Dana Reed",
            "summary second",
            $"previous {ShaA} a b.txt",
            "filename a b.txt",
            "\tthree\r",
            $"{ShaA} 4 4 1",
            "\t",
        ]);

        Assert.Equal(["one", "two", "three\r", string.Empty], result.Lines);
        Assert.Equal(3, result.Entries.Count);
        Assert.Equal((1, 2), (result.Entries[0].FinalLine, result.Entries[0].LineCount));
        Assert.Equal(ShaB, result.Entries[1].Commit.Sha);
        Assert.Equal(ShaA, result.Entries[1].Commit.PreviousSha);
        Assert.Same(result.Entries[0].Commit, result.Entries[2].Commit);
        Assert.True(result.Entries[2].Commit.IsBoundary);
    }

    [Fact]
    public void ParsePorcelain_EmptyOutput_ReturnsNothing()
    {
        var result = BlameParser.ParsePorcelain([]);

        Assert.Empty(result.Entries);
        Assert.Empty(result.Lines);
    }
}
