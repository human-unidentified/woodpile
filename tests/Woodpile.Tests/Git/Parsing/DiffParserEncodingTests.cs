using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Parsing;

public sealed class DiffParserEncodingTests
{
    [Theory]
    [InlineData(" \uFFFD", true)]
    [InlineData("+\uFFFD", true)]
    [InlineData("-\uFFFD", true)]
    [InlineData("+\u041F\u0440\u0438\u0432\u0435\u0442", false)]
    [InlineData("+plain", false)]
    public void Parse_FlagsReplacementCharacterInHunkLines(string line, bool expected)
    {
        var patch = "diff --git a/f b/f\n--- a/f\n+++ b/f\n@@ -1 +1 @@\n ok\n@@ -9 +9 @@\n" + line + "\n";

        var file = Assert.Single(DiffParser.Parse(patch));

        Assert.Equal(expected, file.HasDecodingErrors);
    }

    [Fact]
    public void Parse_SetsTheFlagPerFile()
    {
        const string patch = "diff --git a/a b/a\n@@ -1 +1 @@\n+\uFFFD\ndiff --git a/b b/b\n@@ -1 +1 @@\n+ok\n";

        var files = DiffParser.Parse(patch);

        Assert.Equal([true, false], files.Select(file => file.HasDecodingErrors));
    }
}
