using Woodpile.Core.Model;
using Woodpile.Core.Parsing;
using Woodpile.Core.Tests.Fixtures;

namespace Woodpile.Core.Tests.Parsing;

public sealed class DiffParserTests
{
    [Fact]
    public void Parse_ModifiedFile_ParsesLineNumbersAndText()
    {
        const string patch = """
            diff --git a/src/App.cs b/src/App.cs
            index 1111111..2222222 100644
            --- a/src/App.cs
            +++ b/src/App.cs
            @@ -10,5 +10,6 @@ public class App
             context line
            -old line
            +new line
            +another line
             final context
            """;

        var files = DiffParser.Parse(patch);

        var file = Assert.Single(files);
        Assert.Equal("src/App.cs", file.OldPath);
        Assert.Equal("src/App.cs", file.NewPath);
        Assert.False(file.IsBinary);
        Assert.False(file.IsNewFile);
        Assert.False(file.IsDeletedFile);
        var hunk = Assert.Single(file.Hunks);
        Assert.StartsWith("@@ -10,5 +10,6 @@", hunk.Header);
        Assert.Equal(6, hunk.Lines.Count);
        Assert.Equal(DiffLineKind.HunkHeader, hunk.Lines[0].Kind);
        Assert.Equal(hunk.Header, hunk.Lines[0].Text);

        Assert.Equal(new DiffLine(DiffLineKind.Context, 10, 10, "context line"), hunk.Lines[1]);
        Assert.Equal(new DiffLine(DiffLineKind.Removed, 11, null, "old line"), hunk.Lines[2]);
        Assert.Equal(new DiffLine(DiffLineKind.Added, null, 11, "new line"), hunk.Lines[3]);
        Assert.Equal(new DiffLine(DiffLineKind.Added, null, 12, "another line"), hunk.Lines[4]);
        Assert.Equal(new DiffLine(DiffLineKind.Context, 12, 13, "final context"), hunk.Lines[5]);
    }

    [Fact]
    public void Parse_HunkHeader_IsFirstLineOfEveryHunk()
    {
        const string patch = """
            diff --git a/file.txt b/file.txt
            --- a/file.txt
            +++ b/file.txt
            @@ -1,2 +1,2 @@
            -old
            +new
            @@ -10 +10 @@
            -a
            +b
            """;

        var lines = Assert.Single(DiffParser.Parse(patch)).Hunks;
        Assert.Equal(2, lines.Count);
        Assert.Equal(DiffLineKind.HunkHeader, lines[0].Lines[0].Kind);
        Assert.Equal("@@ -1,2 +1,2 @@", lines[0].Lines[0].Text);
        Assert.Equal(DiffLineKind.HunkHeader, lines[1].Lines[0].Kind);
        Assert.Equal("@@ -10 +10 @@", lines[1].Lines[0].Text);
    }

    [Fact]
    public void Parse_NewAndDeletedFiles_WithSpacesAndCyrillic()
    {
        const string patch = """
            diff --git a/new file.txt b/new file.txt
            new file mode 100644
            index 0000000..1111111
            --- /dev/null
            +++ b/new file.txt
            @@ -0,0 +1,2 @@
            +one
            +two
            diff --git a/удалённый файл.txt b/удалённый файл.txt
            deleted file mode 100644
            index 1111111..0000000
            --- a/удалённый файл.txt
            +++ /dev/null
            @@ -1 +0,0 @@
            -bye
            """;

        var files = DiffParser.Parse(patch);

        Assert.Equal(2, files.Count);
        Assert.True(files[0].IsNewFile);
        Assert.Equal(string.Empty, files[0].OldPath);
        Assert.Equal("new file.txt", files[0].NewPath);
        Assert.Equal(3, files[0].Hunks[0].Lines.Count);
        Assert.Equal(1, files[0].Hunks[0].Lines[1].NewNo);

        Assert.True(files[1].IsDeletedFile);
        Assert.Equal("удалённый файл.txt", files[1].OldPath);
        Assert.Equal(string.Empty, files[1].NewPath);
        Assert.Equal(1, files[1].Hunks[0].Lines[1].OldNo);
    }

    [Fact]
    public void Parse_ModifiedFilePathWithSpace_TrimsTrailingTabFromHeaderPaths()
    {
        const string patch = "diff --git a/sub dir/a b.txt b/sub dir/a b.txt\n"
            + "index 3367afd..3e75765 100644\n"
            + "--- a/sub dir/a b.txt\t\n"
            + "+++ b/sub dir/a b.txt\t\n"
            + "@@ -1 +1 @@\n"
            + "-old\n"
            + "+\tnew\t\n";

        var file = Assert.Single(DiffParser.Parse(patch));

        Assert.Equal("sub dir/a b.txt", file.OldPath);
        Assert.Equal("sub dir/a b.txt", file.NewPath);
        Assert.Equal("\tnew\t", file.Hunks[0].Lines[2].Text);
    }

    [Fact]
    public void Parse_NewFilePathWithSpace_TrimsTrailingTabFromHeaderPath()
    {
        const string patch = "diff --git a/new file.txt b/new file.txt\n"
            + "new file mode 100644\n"
            + "index 0000000..1111111\n"
            + "--- /dev/null\n"
            + "+++ b/new file.txt\t\n"
            + "@@ -0,0 +1 @@\n"
            + "+content\n";

        var file = Assert.Single(DiffParser.Parse(patch));

        Assert.True(file.IsNewFile);
        Assert.Equal(string.Empty, file.OldPath);
        Assert.Equal("new file.txt", file.NewPath);
    }

    [Fact]
    public void Parse_RenamedFile_KeepsOldAndNewPaths()
    {
        const string patch = """
            diff --git a/old name.txt b/new name.txt
            similarity index 90%
            rename from old name.txt
            rename to new name.txt
            --- a/old name.txt
            +++ b/new name.txt
            @@ -1 +1 @@
            -a
            +b
            """;

        var files = DiffParser.Parse(patch);

        var file = Assert.Single(files);
        Assert.True(file.IsRenamed);
        Assert.Equal("old name.txt", file.OldPath);
        Assert.Equal("new name.txt", file.NewPath);
        Assert.Equal(3, file.Hunks[0].Lines.Count);
    }

    [Fact]
    public void Parse_PureRename_HasNoHunks()
    {
        const string patch = """
            diff --git a/old name.txt b/new name.txt
            similarity index 100%
            rename from old name.txt
            rename to new name.txt
            """;

        var file = Assert.Single(DiffParser.Parse(patch));

        Assert.True(file.IsRenamed);
        Assert.Equal("old name.txt", file.OldPath);
        Assert.Equal("new name.txt", file.NewPath);
        Assert.Empty(file.Hunks);
    }

    [Fact]
    public void Parse_BinaryFile_MarksBinaryWithoutHunks()
    {
        const string patch = """
            diff --git a/image.png b/image.png
            index 1111111..2222222 100644
            Binary files a/image.png and b/image.png differ
            """;

        var files = DiffParser.Parse(patch);

        var file = Assert.Single(files);
        Assert.True(file.IsBinary);
        Assert.Empty(file.Hunks);
    }

    [Fact]
    public void Parse_NoNewlineMarker_MarksLinesNoNewline()
    {
        const string patch = "diff --git a/file.txt b/file.txt\n" +
            "--- a/file.txt\n" +
            "+++ b/file.txt\n" +
            "@@ -1 +1 @@\n" +
            "-old\n" +
            "\\ No newline at end of file\n" +
            "+new\n" +
            "\\ No newline at end of file\n";

        var files = DiffParser.Parse(patch);

        var lines = Assert.Single(files).Hunks[0].Lines;
        Assert.Equal(3, lines.Count);
        Assert.Equal(DiffLineKind.HunkHeader, lines[0].Kind);
        Assert.Equal("old", lines[1].Text);
        Assert.Equal("new", lines[2].Text);
        Assert.True(lines[1].NoNewline);
        Assert.True(lines[2].NoNewline);
    }

    [Fact]
    public void Parse_CrlfContent_KeepsCarriageReturns()
    {
        const string patch = "diff --git a/file.txt b/file.txt\n"
            + "--- a/file.txt\n"
            + "+++ b/file.txt\n"
            + "@@ -1,2 +1,2 @@\n"
            + "-old\r\n"
            + "+new\r\n"
            + " context\r\n";

        var file = Assert.Single(DiffParser.Parse(patch));

        Assert.Equal("file.txt", file.OldPath);
        Assert.Equal("file.txt", file.NewPath);
        var lines = Assert.Single(file.Hunks).Lines;
        Assert.Equal(4, lines.Count);
        Assert.Equal("old\r", lines[1].Text);
        Assert.Equal("new\r", lines[2].Text);
        Assert.Equal("context\r", lines[3].Text);
    }

    [Fact]
    public void Parse_EmbeddedCarriageReturn_DoesNotSplitLine()
    {
        const string patch = "diff --git a/file.txt b/file.txt\n"
            + "--- a/file.txt\n"
            + "+++ b/file.txt\n"
            + "@@ -1 +1 @@\n"
            + "-old\rstill\n"
            + "+new\rstill\n";

        var lines = Assert.Single(DiffParser.Parse(patch)).Hunks[0].Lines;

        Assert.Equal(3, lines.Count);
        Assert.Equal("old\rstill", lines[1].Text);
        Assert.Equal("new\rstill", lines[2].Text);
    }

    [Fact]
    public void Parse_EmptyContextLine_IsKept()
    {
        const string patch = "diff --git a/file.txt b/file.txt\n"
            + "--- a/file.txt\n"
            + "+++ b/file.txt\n"
            + "@@ -1,3 +1,3 @@\n"
            + " first\n"
            + "\n"
            + "-old\n"
            + "+new\n";

        var lines = Assert.Single(DiffParser.Parse(patch)).Hunks[0].Lines;

        Assert.Equal(5, lines.Count);
        Assert.Equal(new DiffLine(DiffLineKind.Context, 2, 2, string.Empty), lines[2]);
        Assert.Equal(new DiffLine(DiffLineKind.Removed, 3, null, "old"), lines[3]);
        Assert.Equal(new DiffLine(DiffLineKind.Added, null, 3, "new"), lines[4]);
    }

    [Fact]
    public void ParseNameStatus_ParsesModifiedRenamedAndAdded()
    {
        var output = string.Join('\0',
            "M", "src/файл с пробелом.txt",
            "R100", "old.txt", "new.txt",
            "A", "added.cs",
            string.Empty);

        var changes = DiffParser.ParseNameStatus(output);

        Assert.Equal(3, changes.Count);
        Assert.Equal(new FileChange("src/файл с пробелом.txt", null, FileChangeStatus.Modified, false), changes[0]);
        Assert.Equal(new FileChange("new.txt", "old.txt", FileChangeStatus.Renamed, false), changes[1]);
        Assert.Equal(new FileChange("added.cs", null, FileChangeStatus.Added, false), changes[2]);
    }

    [Fact]
    public async Task ReadDiffsAsync_IntegrationWithTempRepo()
    {
        using var repo = new TempRepo();
        repo.WriteFile("tracked.txt", "one\ntwo\n");
        repo.Commit("Base commit");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        repo.WriteFile("tracked.txt", "one\nthree\n");
        var parser = new DiffParser(repo.Runner);
        var working = await parser.ReadWorkingDiffAsync(repo.RepoPath);
        var workingFile = Assert.Single(working);
        Assert.Equal("tracked.txt", workingFile.NewPath);
        Assert.Contains(workingFile.Hunks[0].Lines, l => l.Kind == DiffLineKind.Removed && l.Text == "two");
        Assert.Contains(workingFile.Hunks[0].Lines, l => l.Kind == DiffLineKind.Added && l.Text == "three");

        repo.WriteFile("added.txt", "hello\n");
        repo.Run("add", "added.txt");
        var staged = await parser.ReadWorkingDiffAsync(repo.RepoPath, staged: true);
        var stagedFile = Assert.Single(staged);
        Assert.Equal("added.txt", stagedFile.NewPath);
        Assert.True(stagedFile.IsNewFile);

        var commitDiff = await parser.ReadCommitDiffAsync(repo.RepoPath, head);
        var commitFile = Assert.Single(commitDiff);
        Assert.Equal("tracked.txt", commitFile.NewPath);
        Assert.True(commitFile.IsNewFile);

        var commitChanges = await parser.ReadCommitFileChangesAsync(repo.RepoPath, head);
        var change = Assert.Single(commitChanges);
        Assert.Equal("tracked.txt", change.Path);
        Assert.Equal(FileChangeStatus.Added, change.Status);
    }

    [Fact]
    public async Task ReadWorkingDiffAsync_StagedPureRenameWithBothPaths_HasNoHunks()
    {
        using var repo = new TempRepo();
        const string oldPath = "старый файл.txt";
        const string newPath = "новый файл.txt";
        repo.WriteFile(oldPath, "one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        repo.Commit("Base commit");
        repo.Run("mv", oldPath, newPath);

        var parser = new DiffParser(repo.Runner);
        var files = await parser.ReadWorkingDiffAsync(repo.RepoPath, newPath, staged: true, oldPath: oldPath);

        var file = Assert.Single(files);
        Assert.True(file.IsRenamed);
        Assert.Equal(oldPath, file.OldPath);
        Assert.Equal(newPath, file.NewPath);
        Assert.Empty(file.Hunks);
    }

    [Fact]
    public async Task ReadWorkingDiffAsync_StagedRenameWithOneEditedLine_HasOneHunkPair()
    {
        using var repo = new TempRepo();
        const string oldPath = "old name.txt";
        const string newPath = "new name.txt";
        repo.WriteFile(oldPath, "one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        repo.Commit("Base commit");
        repo.Run("mv", oldPath, newPath);
        repo.WriteFile(newPath, "one\ntwo\nthree\nfour\nfive\nsix\nchanged\n");
        repo.Run("add", newPath);

        var parser = new DiffParser(repo.Runner);
        var files = await parser.ReadWorkingDiffAsync(repo.RepoPath, newPath, staged: true, oldPath: oldPath);

        var file = Assert.Single(files);
        Assert.True(file.IsRenamed);
        var hunk = Assert.Single(file.Hunks);
        Assert.Equal(DiffLineKind.HunkHeader, hunk.Lines[0].Kind);
        Assert.Equal(new DiffLine(DiffLineKind.Removed, 7, null, "seven"), Assert.Single(hunk.Lines, line => line.Kind == DiffLineKind.Removed));
        Assert.Equal(new DiffLine(DiffLineKind.Added, null, 7, "changed"), Assert.Single(hunk.Lines, line => line.Kind == DiffLineKind.Added));
    }

    [Fact]
    public async Task ReadCommitAndComparisonDiffs_RenamedFileWithBothPaths_HasNoHunks()
    {
        using var repo = new TempRepo();
        const string oldPath = "старый файл.txt";
        const string newPath = "новый файл.txt";
        repo.WriteFile(oldPath, "one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        repo.Commit("Base commit");
        var baseSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("mv", oldPath, newPath);
        repo.Commit("Rename only");
        var headSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        var parser = new DiffParser(repo.Runner);
        var change = Assert.Single(await parser.ReadCommitFileChangesAsync(repo.RepoPath, headSha));
        Assert.Equal(FileChangeStatus.Renamed, change.Status);
        Assert.Equal(oldPath, change.OldPath);
        Assert.Equal(newPath, change.Path);

        var commitFile = Assert.Single(await parser.ReadCommitDiffAsync(repo.RepoPath, headSha, change.Path, change.OldPath));
        Assert.True(commitFile.IsRenamed);
        Assert.Equal(oldPath, commitFile.OldPath);
        Assert.Equal(newPath, commitFile.NewPath);
        Assert.Empty(commitFile.Hunks);

        var comparisonFile = Assert.Single(await parser.ReadComparisonDiffAsync(repo.RepoPath, baseSha, headSha, change.Path, change.OldPath));
        Assert.True(comparisonFile.IsRenamed);
        Assert.Empty(comparisonFile.Hunks);
    }

    [Fact]
    public async Task ReadCommitDiffAsync_RenamedAndEditedFile_HasOneHunkPair()
    {
        using var repo = new TempRepo();
        const string oldPath = "old file.txt";
        const string newPath = "new file.txt";
        repo.WriteFile(oldPath, "one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        repo.Commit("Base commit");
        repo.Run("mv", oldPath, newPath);
        repo.WriteFile(newPath, "one\ntwo\nthree\nfour\nfive\nsix\nchanged\n");
        repo.Commit("Rename and edit");
        var headSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        var parser = new DiffParser(repo.Runner);
        var file = Assert.Single(await parser.ReadCommitDiffAsync(repo.RepoPath, headSha, newPath, oldPath));

        Assert.True(file.IsRenamed);
        var hunk = Assert.Single(file.Hunks);
        Assert.Equal(new DiffLine(DiffLineKind.Removed, 7, null, "seven"), Assert.Single(hunk.Lines, line => line.Kind == DiffLineKind.Removed));
        Assert.Equal(new DiffLine(DiffLineKind.Added, null, 7, "changed"), Assert.Single(hunk.Lines, line => line.Kind == DiffLineKind.Added));
    }

    [Fact]
    public async Task ReadCommitDiffAsync_MultiplePaths_ReturnsOnlySelectedFiles()
    {
        using var repo = new TempRepo();
        repo.WriteFile("one.txt", "one\n");
        repo.WriteFile("two.txt", "two\n");
        repo.WriteFile("three.txt", "three\n");
        repo.Commit("Base commit");
        repo.WriteFile("one.txt", "one changed\n");
        repo.WriteFile("two.txt", "two changed\n");
        repo.WriteFile("three.txt", "three changed\n");
        repo.Commit("Change all");
        var headSha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

        var parser = new DiffParser(repo.Runner);
        var files = await parser.ReadCommitDiffAsync(repo.RepoPath, headSha, ["one.txt", "three.txt"]);

        Assert.Equal(2, files.Count);
        Assert.Contains(files, file => file.NewPath == "one.txt");
        Assert.Contains(files, file => file.NewPath == "three.txt");
        Assert.DoesNotContain(files, file => file.NewPath == "two.txt");
    }
}
