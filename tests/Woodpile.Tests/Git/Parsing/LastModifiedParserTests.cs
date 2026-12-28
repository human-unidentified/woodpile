using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class LastModifiedParserTests
{
    private const string Oid = "0123456789012345678901234567890123456789";

    [Fact]
    public void EmptyOutputHasNoEntries() => Assert.Empty(LastModifiedParser.Parse(string.Empty));

    [Fact]
    public void PreservesPathsAndSharedObjectIds()
    {
        var paths = new[] { "folder/", "space name", "кириллица", "a\tb\nc", "[x]*?" };
        var output = string.Concat(paths.Select(path => $"{Oid}\t{path}\0"));

        var result = LastModifiedParser.Parse(output);

        Assert.Equal(paths.Length, result.Count);
        foreach (var path in paths)
        {
            Assert.Equal(Oid, result[path]);
        }
    }

    [Theory]
    [InlineData("not-an-oid\tpath\0")]
    [InlineData("0123456789012345678901234567890123456789\tpath")]
    [InlineData("0123456789012345678901234567890123456789\t\0")]
    [InlineData("0123456789012345678901234567890123456789 path\0")]
    [InlineData("0123456789012345678901234567890123456789\tpath\00123456789012345678901234567890123456789\tpath\0")]
    public void RejectsMalformedOrTruncatedOutput(string output) =>
        Assert.Throws<FormatException>(() => LastModifiedParser.Parse(output));
}
