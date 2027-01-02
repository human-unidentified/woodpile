using Woodpile.App.Controls;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class BlameLayoutTests
{
    [Theory]
    [InlineData(0, 100, 20, 100, 0, 5)]
    [InlineData(45, 100, 20, 100, 2, 8)]
    [InlineData(1900, 500, 20, 100, 95, 99)]
    [InlineData(0, 100, 20, 0, 0, -1)]
    public void VisibleRange_ClampsToLines(double offset, double viewport, double row, int count, int first, int last)
    {
        Assert.Equal((first, last), BlameLayout.VisibleRange(offset, viewport, row, count));
    }

    [Theory]
    [InlineData(-1, -1)]
    [InlineData(0, 0)]
    [InlineData(19.9, 0)]
    [InlineData(20, 1)]
    [InlineData(199, 9)]
    [InlineData(200, -1)]
    public void LineAt_MapsYToLine(double y, int expected)
    {
        Assert.Equal(expected, BlameLayout.LineAt(y, 20, 10));
    }

    [Theory]
    [InlineData(5, 0, 200, 0)]
    [InlineData(2, 100, 100, 40)]
    [InlineData(8, 0, 100, 80)]
    [InlineData(0, 0, 100, 0)]
    public void OffsetToReveal_MovesOnlyWhenLineIsHidden(int line, double offset, double viewport, double expected)
    {
        Assert.Equal(expected, BlameLayout.OffsetToReveal(line, 20, offset, viewport));
    }

    [Fact]
    public void OffsetToReveal_LineBelowViewport_AlignsItToTheBottom()
    {
        Assert.Equal(60, BlameLayout.OffsetToReveal(7, 20, 0, 100));
    }

    [Fact]
    public void GroupNavigation_JumpsBetweenGroupStartsAndStopsAtEnds()
    {
        var model = new BlameModel(7);
        model.Apply(
        [
            new BlameEntry(Commit("a1"), 1, 1, 2),
            new BlameEntry(Commit("b2"), 3, 3, 3),
            new BlameEntry(Commit("c3"), 6, 6, 2),
        ]);

        Assert.Equal(2, BlameLayout.NextGroupStart(model, 0));
        Assert.Equal(5, BlameLayout.NextGroupStart(model, 3));
        Assert.Equal(6, BlameLayout.NextGroupStart(model, 6));
        Assert.Equal(2, BlameLayout.PreviousGroupStart(model, 5));
        Assert.Equal(0, BlameLayout.PreviousGroupStart(model, 3));
        Assert.Equal(1, BlameLayout.PreviousGroupStart(model, 1));
    }

    [Theory]
    [InlineData(1000, true, true)]
    [InlineData(520, true, false)]
    [InlineData(410, false, false)]
    public void Columns_InANarrowView_DropTheDateThenTheName(double width, bool name, bool date)
    {
        var columns = BlameColumns.Create(charWidth: 8, gutterWidth: 40, width: width);

        Assert.Equal(name, columns.NameX < columns.AuthorWidth);
        Assert.Equal(date, columns.DateX < columns.AuthorWidth);
        Assert.True(width - columns.TextLeft >= 30 * 8);
    }

    [Fact]
    public void PageLines_KeepsOneLineOfContext()
    {
        Assert.Equal(9, BlameLayout.PageLines(200, 20));
        Assert.Equal(1, BlameLayout.PageLines(10, 20));
    }

    [Fact]
    public void Columns_AreInOrderAndHitTestingFindsEachArea()
    {
        var columns = BlameColumns.Create(charWidth: 8, gutterWidth: 40);

        Assert.True(columns.ShaX < columns.NameX && columns.NameX < columns.DateX && columns.DateX < columns.AuthorWidth);
        Assert.True(columns.AuthorWidth < columns.GutterLeft && columns.GutterRight < columns.TextLeft);
        Assert.Equal(BlameArea.None, columns.AreaAt(-1));
        Assert.Equal(BlameArea.Author, columns.AreaAt(0));
        Assert.Equal(BlameArea.Author, columns.AreaAt(columns.AuthorWidth - 1));
        Assert.Equal(BlameArea.Gutter, columns.AreaAt(columns.GutterLeft + 1));
        Assert.Equal(BlameArea.Text, columns.AreaAt(columns.TextLeft));
    }

    [Fact]
    public void Columns_GrowWithTheFont()
    {
        var small = BlameColumns.Create(7, MonoTextMetrics.GutterWidth(12));
        var large = BlameColumns.Create(12, MonoTextMetrics.GutterWidth(20));

        Assert.True(large.TextLeft > small.TextLeft);
        Assert.True(MonoTextMetrics.RowHeight(20) > MonoTextMetrics.RowHeight(12));
    }

    [Fact]
    public void Columns_WithoutAuthorColumn_RemoveStripAndAuthorPlace()
    {
        var columns = BlameColumns.Create(charWidth: 8, gutterWidth: 40, showAuthorColumn: false);

        Assert.Equal(0, columns.StripWidth);
        Assert.Equal(0, columns.AuthorWidth);
        Assert.Equal(0, columns.GutterLeft);
        Assert.Equal(40, columns.GutterRight);
        Assert.Equal(48, columns.TextLeft);
        Assert.Equal(BlameArea.None, columns.AreaAt(-1));
        Assert.Equal(BlameArea.Gutter, columns.AreaAt(0));
        Assert.Equal(BlameArea.Gutter, columns.AreaAt(39));
        Assert.Equal(BlameArea.Text, columns.AreaAt(40));
        Assert.Equal(BlameArea.Text, columns.AreaAt(48));
        foreach (var x in new[] { 0.0, 4.0, 20.0, 39.0, 40.0, 100.0 })
        {
            Assert.NotEqual(BlameArea.Author, columns.AreaAt(x));
        }
    }

    [Fact]
    public void LineNumberGutter_GrowsForFiveDigitNumbers()
    {
        var fourDigits = MonoTextMetrics.LineNumberGutterWidth(13, 6.5, 9999);
        var fiveDigits = MonoTextMetrics.LineNumberGutterWidth(13, 6.5, 10000);

        Assert.Equal(MonoTextMetrics.GutterWidth(13), fourDigits);
        Assert.True(fiveDigits > fourDigits);
        Assert.Equal(Math.Ceiling(5 * 6.5) + (MonoTextMetrics.NumberPadding * 2), fiveDigits);
    }

    [Fact]
    public void MonoTextLine_MeasuresAsciiCyrillicWideTabsAndGraphemes()
    {
        var ascii = MonoTextLine.Analyze("abc");
        Assert.Equal(3, ascii.Cells);
        Assert.True(ascii.UniformCells);
        Assert.True(ascii.IsAsciiCellLine);

        var cyrillic = MonoTextLine.Analyze("привет");
        Assert.Equal(6, cyrillic.Cells);
        Assert.True(cyrillic.UniformCells);
        Assert.False(cyrillic.IsAsciiCellLine);

        var wide = MonoTextLine.Analyze("a漢b");
        Assert.Equal(4, wide.Cells);
        Assert.False(wide.UniformCells);

        var tab = MonoTextLine.Analyze("a\tb");
        Assert.Equal(5, tab.Cells);
        Assert.False(tab.UniformCells);

        Assert.Equal(1, MonoTextLine.Analyze("e\u0301").Cells);
        Assert.False(MonoTextLine.Analyze("e\u0301").UniformCells);
        Assert.Equal(2, MonoTextLine.Analyze("👍🏽").Cells);
        Assert.Equal(2, MonoTextLine.Analyze("👨‍👩‍👧‍👦").Cells);
        Assert.Equal(2, MonoTextLine.Analyze("❤\uFE0F").Cells);
        Assert.Equal(2, MonoTextLine.Analyze("1\uFE0F\u20E3").Cells);
        Assert.Equal(2, MonoTextLine.Analyze("🇺🇸").Cells);
        Assert.Equal(2, MonoTextLine.Analyze("𠀀").Cells);
        Assert.Equal(1, MonoTextLine.Analyze("a\uFE0E").Cells);
    }

    [Fact]
    public void MonoTextLine_SlicesWholeGraphemeClustersAtCellBoundaries()
    {
        var ascii = MonoTextLine.Analyze("abcdef");
        Assert.Equal("cd", ascii.Slice(2, 4, out var start));
        Assert.Equal(2, start);

        var wide = MonoTextLine.Analyze("a漢b");
        Assert.Equal("漢b", wide.Slice(1, 4, out start));
        Assert.Equal(1, start);
        Assert.Equal("a漢", wide.Slice(0, 2, out start));
        Assert.Equal(0, start);
        Assert.Equal("漢", wide.Slice(2, 3, out start));
        Assert.Equal(1, start);

        var nfd = MonoTextLine.Analyze("e\u0301x");
        Assert.Equal("e\u0301", nfd.Slice(0, 1, out start));
        Assert.Equal(0, start);
        Assert.Equal("x", nfd.Slice(1, 2, out start));
        Assert.Equal(1, start);
        Assert.Equal("e\u0301", nfd.Slice(0, 1, out _));

        Assert.Equal("👍🏽", MonoTextLine.Analyze("👍🏽").Slice(0, 1, out start));
        Assert.Equal(0, start);
        Assert.Equal("👍🏽", MonoTextLine.Analyze("👍🏽").Slice(1, 2, out start));
        Assert.Equal(0, start);

        var family = "👨‍👩‍👧‍👦";
        Assert.Equal(family, MonoTextLine.Analyze(family).Slice(0, 1, out _));
        Assert.Equal(family, MonoTextLine.Analyze(family).Slice(1, 2, out _));

        Assert.Equal("❤\uFE0F", MonoTextLine.Analyze("❤\uFE0F").Slice(0, 1, out _));
        Assert.Equal("1\uFE0F\u20E3", MonoTextLine.Analyze("1\uFE0F\u20E3").Slice(0, 1, out _));
        Assert.Equal("a\uFE0E", MonoTextLine.Analyze("a\uFE0E").Slice(0, 1, out _));
        Assert.Equal("🇺🇸", MonoTextLine.Analyze("🇺🇸").Slice(0, 1, out _));
        Assert.Equal("𠀀", MonoTextLine.Analyze("𠀀").Slice(0, 1, out _));

        var tabs = MonoTextLine.Analyze("a\tb");
        Assert.Equal("   ", tabs.Slice(1, 4, out start));
        Assert.Equal(1, start);

        Assert.Equal(3, wide.CellForCharacter(2));
        Assert.Equal(4, wide.CellForCharacter(3));
        var emoji = MonoTextLine.Analyze("a😀b");
        Assert.Equal(1, emoji.CellForCharacter(1));
        Assert.Equal(1, emoji.CellForCharacter(2));
        Assert.Equal(3, emoji.CellForCharacter(3));
        emoji.CellRangeForCharacters(2, 1, out var startCell, out var endCell);
        Assert.Equal(1, startCell);
        Assert.Equal(3, endCell);
        nfd.CellRangeForCharacters(0, 1, out startCell, out endCell);
        Assert.Equal(0, startCell);
        Assert.Equal(1, endCell);
    }

    [Fact]
    public void MonoTextLine_TwoMiBAsciiLine_MeasuresAndSlicesWithoutFullTextLayout()
    {
        const int size = 2 * 1024 * 1024;
        var line = MonoTextLine.Analyze(new string('x', size));

        var slice = line.Slice(1_000_000, 1_000_100, out var start);
        Assert.Equal(size, line.Cells);
        Assert.True(line.UniformCells);
        Assert.Equal(100, slice.Length);
        Assert.Equal(1_000_000, start);
        Assert.True(line.LastExaminedClusters <= 100, $"Scanned {line.LastExaminedClusters} clusters.");
    }

    [Fact]
    public void MonoTextLine_LongNonuniformLine_BoundsWorkAndAllocationPerSlice()
    {
        const int size = 2 * 1024 * 1024;
        var line = MonoTextLine.Analyze("\t" + new string('x', size - 1));
        Assert.Equal(size + 3, line.Cells);
        Assert.False(line.UniformCells);

        var first = line.Slice(2_000_000, 2_000_100, out var start);
        Assert.Equal(new string('x', 100), first);
        Assert.Equal(2_000_000, start);
        Assert.True(line.ChunkCount > 1000);
        Assert.True(line.LastExaminedClusters <= 512, $"Scanned {line.LastExaminedClusters} clusters.");

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            var slice = line.Slice(2_000_000 + (i * 3), 2_000_100 + (i * 3), out _);
            Assert.Equal(100, slice.Length);
            Assert.True(line.LastExaminedClusters <= 512, $"Scanned {line.LastExaminedClusters} clusters.");
        }

        var allocatedPerSlice = (GC.GetAllocatedBytesForCurrentThread() - before) / 100.0;
        Assert.True(allocatedPerSlice < 4096, $"Allocated {allocatedPerSlice:N0} bytes per slice.");

        Assert.Equal(2_000_007, line.CellForCharacter(2_000_004));
        Assert.True(line.LastExaminedClusters <= 512);

        var hetero = string.Concat(Enumerable.Repeat("aé中👍🏽e\u0301", 20000));
        var mixed = MonoTextLine.Analyze(hetero);
        Assert.Equal(140_000, mixed.Cells);
        var mixedSlice = mixed.Slice(100_000, 100_100, out _);
        Assert.False(string.IsNullOrEmpty(mixedSlice));
        Assert.True(mixed.LastExaminedClusters <= 512, $"Scanned {mixed.LastExaminedClusters} clusters.");
    }

    [Theory]
    [InlineData(13, 21)]
    [InlineData(12, 19)]
    [InlineData(6, 10)]
    public void RowHeight_MatchesDiffViewFormula(double fontSize, double expected)
    {
        Assert.Equal(expected, MonoTextMetrics.RowHeight(fontSize));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(29, 0)]
    [InlineData(30, 1)]
    [InlineData(179, 1)]
    [InlineData(180, 2)]
    [InlineData(364, 2)]
    [InlineData(365, 3)]
    [InlineData(1094, 3)]
    [InlineData(1095, 4)]
    [InlineData(-5, 0)]
    public void AgeBucket_FollowsTheThresholds(int days, int bucket)
    {
        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

        Assert.Equal(bucket, BlameAge.Bucket(now.AddDays(-days), now));
    }

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(5 * 60, "5 min ago")]
    [InlineData(3 * 3600, "3 h ago")]
    [InlineData(86400, "1 day ago")]
    [InlineData(5 * 86400, "5 days ago")]
    [InlineData(21 * 86400, "3 weeks ago")]
    [InlineData(90 * 86400, "3 months ago")]
    [InlineData(400 * 86400, "1 year ago")]
    [InlineData(900 * 86400, "2 years ago")]
    public void AgeDescribe_WritesTheAgeAsText(int seconds, string expected)
    {
        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

        Assert.Equal(expected, BlameAge.Describe(now.AddSeconds(-seconds), now));
    }

    private static BlameCommit Commit(string sha) =>
        new(sha, "A", "a@example.invalid", DateTimeOffset.UnixEpoch, "s", false, null, null, "f.txt");
}
