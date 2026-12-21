using Woodpile.Core.Model;
using Woodpile.Core.Parsing;

namespace Woodpile.Core.Tests.Parsing;

public sealed class DiffParserSpecialCaseTests
{
    [Fact]
    public void Parse_ModeChangeOnly_HasPathsAndNoHunks()
    {
        const string patch = """
            diff --git a/run.sh b/run.sh
            old mode 100644
            new mode 100755
            """;

        var file = Assert.Single(DiffParser.Parse(patch));

        Assert.Equal("run.sh", file.OldPath);
        Assert.Equal("run.sh", file.NewPath);
        Assert.Empty(file.Hunks);
        Assert.False(file.IsNewFile);
        Assert.False(file.IsDeletedFile);
        Assert.False(file.IsRenamed);
        Assert.False(file.IsBinary);
    }

    [Fact]
    public void Parse_SubmoduleChange_ReadsSubprojectCommitLines()
    {
        const string patch = """
            diff --git a/libs/child b/libs/child
            index 1111111..2222222 160000
            --- a/libs/child
            +++ b/libs/child
            @@ -1 +1 @@
            -Subproject commit 1111111111111111111111111111111111111111
            +Subproject commit 2222222222222222222222222222222222222222
            """;

        var file = Assert.Single(DiffParser.Parse(patch));

        Assert.Equal("libs/child", file.NewPath);
        var hunk = Assert.Single(file.Hunks);
        Assert.Equal(
            new DiffLine(DiffLineKind.Removed, 1, null, "Subproject commit 1111111111111111111111111111111111111111"),
            hunk.Lines[1]);
        Assert.Equal(
            new DiffLine(DiffLineKind.Added, null, 1, "Subproject commit 2222222222222222222222222222222222222222"),
            hunk.Lines[2]);
    }

    [Fact]
    public void Parse_CopiedFile_KeepsBothPathsWithoutRenameFlag()
    {
        const string patch = """
            diff --git a/original.txt b/copy.txt
            similarity index 100%
            copy from original.txt
            copy to copy.txt
            """;

        var file = Assert.Single(DiffParser.Parse(patch));

        Assert.Equal("original.txt", file.OldPath);
        Assert.Equal("copy.txt", file.NewPath);
        Assert.False(file.IsRenamed);
        Assert.Empty(file.Hunks);
    }

    // Git quotes a path with a double quote, a backslash or a control character, also when core.quotepath is false.
    // These characters cannot be used in file names on Windows, so the tests use sample patches.
    [Fact]
    public void Parse_ModifiedFileWithQuotedPath_UnescapesPath()
    {
        const string patch = """
            diff --git "a/tab\there.txt" "b/tab\there.txt"
            index 1111111..2222222 100644
            --- "a/tab\there.txt"
            +++ "b/tab\there.txt"
            @@ -1 +1 @@
            -old
            +new
            """;

        var file = Assert.Single(DiffParser.Parse(patch));

        Assert.Equal("tab\there.txt", file.OldPath);
        Assert.Equal("tab\there.txt", file.NewPath);
        Assert.Single(file.Hunks);
    }

    [Theory]
    [InlineData("say \\\"hi\\\".txt", "say \"hi\".txt")]
    [InlineData("back\\\\slash.txt", "back\\slash.txt")]
    [InlineData("new\\nline.txt", "new\nline.txt")]
    [InlineData("dir with space/\\001ctrl.txt", "dir with space/\u0001ctrl.txt")]
    [InlineData("\\321\\204\\320\\260\\320\\271\\320\\273.txt", "файл.txt")]
    public void Parse_NewFileWithQuotedPath_UnescapesPath(string quoted, string expected)
    {
        var patch =
            $"diff --git \"a/{quoted}\" \"b/{quoted}\"\n"
            + "new file mode 100644\n"
            + "index 0000000..2222222\n"
            + "--- /dev/null\n"
            + $"+++ \"b/{quoted}\"\n"
            + "@@ -0,0 +1 @@\n"
            + "+text\n";

        var file = Assert.Single(DiffParser.Parse(patch));

        Assert.True(file.IsNewFile);
        Assert.Equal(expected, file.NewPath);
        Assert.Equal(string.Empty, file.OldPath);
    }

    [Fact]
    public void Parse_RenameWithQuotedPaths_UnescapesBothPaths()
    {
        const string patch = """
            diff --git "a/old\tname.txt" "b/new\"name.txt"
            similarity index 100%
            rename from "old\tname.txt"
            rename to "new\"name.txt"
            """;

        var file = Assert.Single(DiffParser.Parse(patch));

        Assert.True(file.IsRenamed);
        Assert.Equal("old\tname.txt", file.OldPath);
        Assert.Equal("new\"name.txt", file.NewPath);
    }
}
