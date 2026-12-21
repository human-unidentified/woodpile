using Woodpile.App.Controls;
using Woodpile.Core.Model;

namespace Woodpile.Core.Tests.App;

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
