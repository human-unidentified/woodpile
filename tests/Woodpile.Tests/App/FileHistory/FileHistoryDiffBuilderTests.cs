using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class FileHistoryDiffBuilderTests
{
    [Fact]
    public void Build_AllFileKinds_AlignsHeadersMessagesAndSources()
    {
        var a = TextFile("a.txt", oldBlob: "a1", newBlob: "a2", lines: [Added("hello\r")]);
        var binary = new DiffFile("binary.bin", "binary.bin", true, false, false, false, []);
        var gitlink = new DiffFile(
            "sub",
            "sub",
            false,
            false,
            false,
            false,
            [new DiffHunk("@@ -1 +1 @@", [Added("Subproject commit abc")])],
            OldBlobId: "sub1",
            NewBlobId: "sub2",
            OldMode: "160000",
            NewMode: "160000");
        var mode = new DiffFile(
            "script.sh",
            "script.sh",
            false,
            false,
            false,
            false,
            [],
            ChangesMode: true,
            OldMode: "100644",
            NewMode: "100755");
        var rename = TextFile("new.txt", "old.txt", oldBlob: "r1", newBlob: "r2");
        var empty = new DiffFile("empty.txt", "empty.txt", false, false, false, false, []);
        var z = TextFile("z.txt", oldBlob: "z1", newBlob: "z2", lines: [Added("last")]);
        var visible = new[] { a, binary, gitlink, mode, rename, empty, z };

        var result = FileHistoryDiffBuilder.Build(visible);

        Assert.False(result.IsTruncated);
        Assert.Equal(7, result.ShownFiles);
        Assert.Equal(7, result.Sources.Count);
        Assert.Equal(SyntaxFileSource.FromBlobs(a), result.Sources[0]);
        Assert.Null(result.Sources[1]);
        Assert.Null(result.Sources[2]);
        Assert.Null(result.Sources[3]);
        Assert.Equal(SyntaxFileSource.FromBlobs(rename), result.Sources[4]);
        Assert.Null(result.Sources[5]);
        Assert.Equal(SyntaxFileSource.FromBlobs(z), result.Sources[6]);

        var headers = result.Lines.Where(line => line.Kind == DiffLineKind.FileHeader).Select(line => line.Text).ToArray();
        Assert.Equal(["a.txt", "binary.bin", "sub", "script.sh", "old.txt → new.txt", "empty.txt", "z.txt"], headers);
        var texts = result.Lines.Select(line => line.Text).ToArray();
        Assert.Contains("hello\r", texts);
        Assert.Contains("Binary file", texts);
        Assert.Contains("Submodule pointer changed.", texts);
        Assert.Contains("File mode changed: 100644 → 100755.", texts);
        Assert.Contains("Renamed from old.txt. No content changes.", texts);
        Assert.Contains("No changes.", texts);
        Assert.Contains("last", texts);
        Assert.DoesNotContain("Subproject commit abc", texts);
        Assert.Null(result.HiddenNotice);
    }

    [Fact]
    public void Build_MultipleBlocksForOnePath_RenameRewriteKeepsBothSidesAndSourcesAligned()
    {
        var deleted = new DiffFile(
            "old.txt",
            string.Empty,
            false,
            false,
            true,
            false,
            [new DiffHunk("@@ -1 +0,0 @@", [new DiffLine(DiffLineKind.Removed, 1, null, "old content")])],
            OldBlobId: "old-blob",
            OldMode: "100644");
        var binary = new DiffFile("image.bin", "image.bin", true, false, false, false, []);
        var added = new DiffFile(
            string.Empty,
            "new.txt",
            false,
            true,
            false,
            false,
            [new DiffHunk("@@ -0,0 +1 @@", [new DiffLine(DiffLineKind.Added, null, 1, "new content")])],
            NewBlobId: "new-blob",
            NewMode: "100644");
        var empty = new DiffFile("empty.txt", "empty.txt", false, false, false, false, []);

        var result = FileHistoryDiffBuilder.Build([deleted, binary, added, empty]);

        Assert.Equal(4, result.ShownFiles);
        Assert.Equal(4, result.Sources.Count);
        Assert.Equal(SyntaxFileSource.FromBlobs(deleted), result.Sources[0]);
        Assert.Null(result.Sources[1]);
        Assert.Equal(SyntaxFileSource.FromBlobs(added), result.Sources[2]);
        Assert.Null(result.Sources[3]);
        var headers = result.Lines.Where(line => line.Kind == DiffLineKind.FileHeader).Select(line => line.Text).ToArray();
        Assert.Equal(["old.txt", "image.bin", "new.txt", "empty.txt"], headers);
        Assert.Contains(result.Lines, line => line.Kind == DiffLineKind.Removed && line.Text == "old content");
        Assert.Contains(result.Lines, line => line.Kind == DiffLineKind.Added && line.Text == "new content");
        Assert.Contains(result.Lines, line => line.Text == "Binary file");
        Assert.Contains(result.Lines, line => line.Text == "No changes.");
    }

    [Fact]
    public void Build_TypeChangeTwoBlocksAtSamePath_KeepsBothSides()
    {
        var regular = new DiffFile(
            "link",
            "link",
            false,
            false,
            true,
            false,
            [new DiffHunk("@@ -1 +0,0 @@", [new DiffLine(DiffLineKind.Removed, 1, null, "regular")])],
            OldBlobId: "regular-blob",
            OldMode: "100644",
            IsTypeChange: true);
        var symlink = new DiffFile(
            "link",
            "link",
            false,
            true,
            false,
            false,
            [new DiffHunk("@@ -0,0 +1 @@", [new DiffLine(DiffLineKind.Added, null, 1, "target/path")])],
            NewBlobId: "link-blob",
            NewMode: "120000",
            IsTypeChange: true);

        var result = FileHistoryDiffBuilder.Build([regular, symlink]);

        Assert.Equal(2, result.ShownFiles);
        Assert.Equal(2, result.Sources.Count);
        Assert.Equal(SyntaxFileSource.FromBlobs(regular), result.Sources[0]);
        Assert.Equal(SyntaxFileSource.FromBlobs(symlink), result.Sources[1]);
        Assert.Equal(2, result.Lines.Count(line => line.Kind == DiffLineKind.FileHeader && line.Text == "link"));
        Assert.Contains(result.Lines, line => line.Kind == DiffLineKind.Removed && line.Text == "regular");
        Assert.Contains(result.Lines, line => line.Kind == DiffLineKind.Added && line.Text == "target/path");
    }

    [Fact]
    public void Build_PerFileHidden_KeepsVisibleNeighborsAndUsesCorrectNotice()
    {
        var hiddenVisible = TextFile("b.txt", oldBlob: "b1", newBlob: "b2");
        var hiddenExact = TextFile("b.txt", oldBlob: "b1", newBlob: "b2", lines: [Added("hidden")]);
        var hiddenResult = FileHistoryDiffBuilder.Build([hiddenVisible], [hiddenExact]);
        Assert.Equal(WhitespaceDiff.NoticeFor(hiddenVisible), hiddenResult.HiddenNotice);
        Assert.Equal(WhitespaceDiff.HiddenNotice, hiddenResult.HiddenNotice);
        Assert.Contains(
            hiddenResult.Lines,
            line => WhitespaceDiff.IsHiddenLine(line) && line.Text == WhitespaceDiff.HiddenNotice);
        Assert.Equal(SyntaxFileSource.FromBlobs(hiddenVisible), hiddenResult.Sources[0]);

        var modeHiddenVisible = new DiffFile(
            "mode.txt",
            "mode.txt",
            false,
            false,
            false,
            false,
            [],
            ChangesMode: true,
            OldMode: "100644",
            NewMode: "100755");
        var modeHiddenExact = new DiffFile(
            "mode.txt",
            "mode.txt",
            false,
            false,
            false,
            false,
            [new DiffHunk("@@ -1 +1 @@", [Added("changed")])],
            ChangesMode: true,
            OldMode: "100644",
            NewMode: "100755");
        var modeResult = FileHistoryDiffBuilder.Build([modeHiddenVisible], [modeHiddenExact]);
        Assert.Equal(WhitespaceDiff.ModeAndHiddenNotice, modeResult.HiddenNotice);
        Assert.Contains(modeResult.Lines, line => WhitespaceDiff.IsHiddenLine(line) && line.Text == WhitespaceDiff.ModeAndHiddenNotice);

        var a = TextFile("a.txt", oldBlob: "a1", newBlob: "a2", lines: [Added("a line")]);
        var c = TextFile("c.txt", oldBlob: "c1", newBlob: "c2", lines: [Added("c line")]);
        var renameVisible = TextFile("new.txt", "old.txt", oldBlob: "r1", newBlob: "r2");
        var renameExact = TextFile("new.txt", "old.txt", oldBlob: "r1", newBlob: "r2", lines: [Added("renamed hidden")]);
        var result = FileHistoryDiffBuilder.Build(
            [a, hiddenVisible, renameVisible, c],
            [TextExact(a), hiddenExact, renameExact, TextExact(c)]);

        Assert.Equal(WhitespaceDiff.SomeHiddenNotice, result.HiddenNotice);
        var lines = result.Lines;
        Assert.Contains(lines, line => line.Text == "a line");
        Assert.Contains(lines, line => line.Text == "c line");
        Assert.Contains(lines, line => line.Kind == DiffLineKind.Message && line.Text == WhitespaceDiff.HiddenNotice);
        var renameLines = lines.SkipWhile(line => line.Kind != DiffLineKind.FileHeader || line.Text != "old.txt → new.txt").Skip(1).Take(2).ToArray();
        Assert.Equal("Renamed from old.txt.", renameLines[0].Text);
        Assert.Equal(WhitespaceDiff.HiddenNotice, renameLines[1].Text);
        Assert.True(WhitespaceDiff.IsHiddenLine(renameLines[1]));
        Assert.Equal(4, result.Sources.Count);
        Assert.Equal(SyntaxFileSource.FromBlobs(a), result.Sources[0]);
        Assert.Equal(SyntaxFileSource.FromBlobs(hiddenVisible), result.Sources[1]);
        Assert.Equal(SyntaxFileSource.FromBlobs(renameVisible), result.Sources[2]);
        Assert.Equal(SyntaxFileSource.FromBlobs(c), result.Sources[3]);
    }

    [Fact]
    public void Build_FiftyFilesFit_AndFiftyOneTruncatesWithPathAndCount()
    {
        var files50 = SmallFiles(50);
        var fifty = FileHistoryDiffBuilder.Build(files50);
        Assert.False(fifty.IsTruncated);
        Assert.Equal(50, fifty.ShownFiles);
        Assert.Equal(100, fifty.Lines.Count);
        Assert.Equal(50, fifty.Sources.Count);
        Assert.DoesNotContain(fifty.Lines, line => line.Text.Contains("not shown", StringComparison.Ordinal));

        var files51 = SmallFiles(51);
        var fiftyOne = FileHistoryDiffBuilder.Build(files51);
        Assert.True(fiftyOne.IsTruncated);
        Assert.Equal(50, fiftyOne.ShownFiles);
        Assert.Equal(50, fiftyOne.Sources.Count);
        Assert.Equal(101, fiftyOne.Lines.Count);
        Assert.Equal(DiffLineKind.Message, fiftyOne.Lines[^1].Kind);
        Assert.Contains("file-050.txt", fiftyOne.Lines[^1].Text);
        Assert.Contains("1", fiftyOne.Lines[^1].Text);
        Assert.Contains("not shown", fiftyOne.Lines[^1].Text);
        Assert.True(fiftyOne.Lines.Count <= FileHistoryDiffBuilder.MaxLines);
    }

    [Theory]
    [InlineData(19999, false, 19999)]
    [InlineData(20000, false, 20000)]
    [InlineData(20001, true, 20000)]
    public void Build_LineLimit_CountsHeadersMessagesAndReservesTruncationLine(
        int totalLines,
        bool truncated,
        int expectedCount)
    {
        var file = TextFile("big.txt", oldBlob: "b1", newBlob: "b2", lines: AddedLines(totalLines - 1));

        var result = FileHistoryDiffBuilder.Build([file]);

        Assert.Equal(truncated, result.IsTruncated);
        Assert.Equal(expectedCount, result.Lines.Count);
        Assert.Equal(1, result.ShownFiles);
        Assert.Single(result.Sources);
        Assert.Equal(SyntaxFileSource.FromBlobs(file), result.Sources[0]);
        var contentLines = truncated ? result.Lines.Take(result.Lines.Count - 1).ToArray() : result.Lines.ToArray();
        Assert.Equal(truncated ? 19999 : totalLines, contentLines.Length);
        if (truncated)
        {
            var last = result.Lines[^1];
            Assert.Equal(DiffLineKind.Message, last.Kind);
            Assert.Contains("big.txt", last.Text);
            Assert.Contains("cut off", last.Text);
            Assert.True(result.Lines.Count <= FileHistoryDiffBuilder.MaxLines);
        }
        else
        {
            Assert.DoesNotContain(result.Lines, line => line.Kind == DiffLineKind.Message);
        }
    }

    [Fact]
    public void Build_LimitInsideFileWithFollowingFiles_NamesCutFileAndRemainingCount()
    {
        var first = TextFile("first.txt", oldBlob: "f1", newBlob: "f2", lines: AddedLines(19990));
        var second = TextFile("second.txt", oldBlob: "s1", newBlob: "s2", lines: AddedLines(20));
        var third = TextFile("third.txt", oldBlob: "t1", newBlob: "t2", lines: [Added("third line")]);

        var result = FileHistoryDiffBuilder.Build([first, second, third]);

        Assert.True(result.IsTruncated);
        Assert.Equal(2, result.ShownFiles);
        Assert.Equal(2, result.Sources.Count);
        Assert.Equal(SyntaxFileSource.FromBlobs(first), result.Sources[0]);
        Assert.Equal(SyntaxFileSource.FromBlobs(second), result.Sources[1]);
        Assert.Equal(FileHistoryDiffBuilder.MaxLines, result.Lines.Count);
        Assert.Equal(19999, result.Lines.Count - 1);
        var last = result.Lines[^1];
        Assert.Equal(DiffLineKind.Message, last.Kind);
        Assert.Contains("second.txt", last.Text);
        Assert.Contains("1 more file not shown", last.Text);
        Assert.DoesNotContain("third line", result.Lines.Select(line => line.Text));
        Assert.Equal(2, result.Lines.Count(line => line.Kind == DiffLineKind.FileHeader));
    }

    [Fact]
    public void Build_EmptyFileWithoutDiff_UsesSingleOrMultiMessage()
    {
        var empty = new DiffFile("a.txt", "a.txt", false, false, false, false, []);

        var single = FileHistoryDiffBuilder.Build([empty], singleFile: true);
        Assert.Equal(2, single.Lines.Count);
        Assert.Equal(DiffLineKind.FileHeader, single.Lines[0].Kind);
        Assert.Equal("a.txt", single.Lines[0].Text);
        Assert.Equal("No changes for this file.", single.Lines[1].Text);
        Assert.Null(single.Sources[0]);

        var multi = FileHistoryDiffBuilder.Build([empty]);
        Assert.Equal("No changes.", multi.Lines[1].Text);
        Assert.Null(multi.HiddenNotice);

        var none = FileHistoryDiffBuilder.Build([]);
        Assert.Empty(none.Lines);
        Assert.Empty(none.Sources);
        Assert.False(none.IsTruncated);
    }

    [Fact]
    public void Build_ControlCharactersInPaths_AreEscapedInDisplayedText()
    {
        var file = TextFile("dir/a\nb\tc.txt", oldBlob: "1", newBlob: "2", lines: [Added("changed")]);
        var result = FileHistoryDiffBuilder.Build([file]);
        Assert.Contains(
            result.Lines,
            line => line.Kind == DiffLineKind.FileHeader && line.Text == "dir/a\\nb\\tc.txt");

        var renamed = TextFile("new\r.txt", oldPath: "old\n.txt", oldBlob: "1", newBlob: "2");
        var renamedResult = FileHistoryDiffBuilder.Build([renamed]);
        Assert.Contains(
            renamedResult.Lines,
            line => line.Kind == DiffLineKind.FileHeader && line.Text == "old\\n.txt \u2192 new\\r.txt");
        Assert.Contains(
            renamedResult.Lines,
            line => line.Kind == DiffLineKind.Context && line.Text == "Renamed from old\\n.txt. No content changes.");

        var files = SmallFiles(50).Append(TextFile("bad\nname.txt", lines: [Added("last")])).ToArray();
        var truncated = FileHistoryDiffBuilder.Build(files);
        Assert.True(truncated.IsTruncated);
        Assert.Contains("bad\\nname.txt", truncated.Lines[^1].Text);
        Assert.Equal("dir/a\nb\tc.txt", file.NewPath);
        Assert.Equal("old\n.txt", renamed.OldPath);
        Assert.Equal("new\r.txt", renamed.NewPath);
    }

    private static DiffFile[] SmallFiles(int count)
    {
        var files = new DiffFile[count];
        for (var i = 0; i < count; i++)
        {
            files[i] = TextFile($"file-{i:D3}.txt", lines: [Added($"line {i}")]);
        }

        return files;
    }

    private static DiffLine Added(string text) => new(DiffLineKind.Added, null, 1, text);

    private static DiffLine[] AddedLines(int count)
    {
        var lines = new DiffLine[count];
        for (var i = 0; i < count; i++)
        {
            lines[i] = Added($"line {i}");
        }

        return lines;
    }

    private static DiffFile TextFile(
        string path,
        string? oldPath = null,
        string? oldBlob = null,
        string? newBlob = null,
        params DiffLine[] lines)
    {
        var old = oldPath ?? path;
        return new DiffFile(
            old,
            path,
            false,
            false,
            false,
            !string.Equals(old, path, StringComparison.Ordinal),
            lines.Length == 0 ? [] : [new DiffHunk("@@ -1 +1 @@", lines)],
            OldBlobId: oldBlob,
            NewBlobId: newBlob);
    }

    private static DiffFile TextExact(DiffFile file) => file;
}
