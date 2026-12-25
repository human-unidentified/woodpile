using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Parsing;

namespace Woodpile.Tests.Git.Ops;

/// <summary>Git writes a path with a tab, a newline, a double quote, a backslash or a control
/// character as a C-style quoted string in patch headers. The characters cannot be used in file
/// names on Windows, so the tests build the diff in memory.</summary>
public sealed class PatchBuilderQuotingTests
{
    [Theory]
    [InlineData("tab\there.txt", "\"a/tab\\there.txt\"", "\"b/tab\\there.txt\"")]
    [InlineData("new\nline.txt", "\"a/new\\nline.txt\"", "\"b/new\\nline.txt\"")]
    [InlineData("say \"hi\".txt", "\"a/say \\\"hi\\\".txt\"", "\"b/say \\\"hi\\\".txt\"")]
    [InlineData("back\\slash.txt", "\"a/back\\\\slash.txt\"", "\"b/back\\\\slash.txt\"")]
    [InlineData("ctrl\u0001file.txt", "\"a/ctrl\\001file.txt\"", "\"b/ctrl\\001file.txt\"")]
    [InlineData("file.txt", "a/file.txt", "b/file.txt")]
    [InlineData("a file.txt", "a/a file.txt", "b/a file.txt")]
    public void Build_ModifiedFile_QuotesHeaderPathsLikeGit(string path, string oldHeader, string newHeader)
    {
        var patch = PatchBuilder.BuildHunk(File(path, path), 0);
        var lines = patch.Split('\n');

        Assert.Equal($"diff --git {oldHeader} {newHeader}", lines[0]);
        Assert.Equal($"--- {oldHeader}", lines[1]);
        Assert.Equal($"+++ {newHeader}", lines[2]);
    }

    [Fact]
    public void Build_NewFile_QuotesOnlyTheNewPath()
    {
        var patch = PatchBuilder.BuildHunk(File(string.Empty, "tab\tnew.txt", isNewFile: true), 0);
        var lines = patch.Split('\n');

        Assert.Equal("diff --git \"a/tab\\tnew.txt\" \"b/tab\\tnew.txt\"", lines[0]);
        Assert.Equal("new file mode 100644", lines[1]);
        Assert.Equal("--- /dev/null", lines[2]);
        Assert.Equal("+++ \"b/tab\\tnew.txt\"", lines[3]);
    }

    [Fact]
    public void Build_TabPath_RoundTripsThroughTheParser()
    {
        var patch = PatchBuilder.BuildHunk(File("tab\there.txt", "tab\there.txt"), 0);

        var parsed = Assert.Single(DiffParser.Parse(patch));

        Assert.Equal("tab\there.txt", parsed.OldPath);
        Assert.Equal("tab\there.txt", parsed.NewPath);
        Assert.Single(parsed.Hunks);
    }

    private static DiffFile File(string oldPath, string newPath, bool isNewFile = false)
    {
        var hunk = new DiffHunk(
            "@@ -1,2 +1,2 @@",
            [
                new DiffLine(DiffLineKind.HunkHeader, null, null, "@@ -1,2 +1,2 @@"),
                new DiffLine(DiffLineKind.Context, isNewFile ? null : 1, 1, "one"),
                new DiffLine(DiffLineKind.Removed, isNewFile ? null : 2, null, "two"),
                new DiffLine(DiffLineKind.Added, null, 2, "changed"),
            ]);
        return new DiffFile(
            oldPath,
            newPath,
            IsBinary: false,
            IsNewFile: isNewFile,
            IsDeletedFile: false,
            IsRenamed: false,
            Hunks: [hunk]);
    }
}
