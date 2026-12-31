using Woodpile.App.Controls;

namespace Woodpile.Tests.App;

public sealed class ContentsCaretTests
{
    [Fact]
    public void CellPositions_RoundTripWithTabs_AcrossTheChunkBoundary()
    {
        var text = string.Concat(Enumerable.Repeat("ab\tc", 200));
        var line = MonoTextLine.Analyze(text);

        for (var index = 0; index <= text.Length; index++)
        {
            var cell = line.CellForCharacter(index);
            Assert.Equal(index, line.CharacterAtCell(cell, nearestEdge: true));
            Assert.Equal(index, line.CharacterAtCell(cell, nearestEdge: false));
        }
    }

    [Fact]
    public void CellPosition_InALongLine_DoesNotScanTheWholeLine()
    {
        var line = MonoTextLine.Analyze(string.Concat(Enumerable.Repeat("abc\tdef ", 250_000)));

        var index = line.CharacterAtCell(line.Cells - 3, nearestEdge: true);

        Assert.InRange(line.LastExaminedClusters, 1, 512);
        Assert.Equal(line.Cells - 3, line.CellForCharacter(index));
    }

    [Fact]
    public void CellPosition_InsideATab_GoesToTheNearestEdge()
    {
        var line = MonoTextLine.Analyze("\tx");

        Assert.Equal(0, line.CharacterAtCell(1.4, nearestEdge: true));
        Assert.Equal(1, line.CharacterAtCell(2.6, nearestEdge: true));
        Assert.Equal(0, line.CharacterAtCell(2.6, nearestEdge: false));
        Assert.Equal(2, line.CharacterAtCell(100, nearestEdge: true));
    }

    [Theory]
    [InlineData("abc def", 4, 3)]
    [InlineData("a e\u0301", 4, 2)]
    [InlineData("a \U0001F600", 4, 2)]
    [InlineData("a\r\n", 3, 1)]
    [InlineData("ab", 1, 0)]
    public void Previous_StaysOnClusterBoundaries(string text, int index, int expected) =>
        Assert.Equal(expected, TextClusters.Previous(text, index));

    [Fact]
    public void Words_KeepCombiningMarksAndSkipSpaces()
    {
        const string text = "one  e\u0301t, two";

        Assert.Equal((5, 8), TextClusters.WordRange(text, 6));
        Assert.Equal(5, TextClusters.NextWord(text, 0));
        Assert.Equal(8, TextClusters.NextWord(text, 5));
        Assert.Equal(5, TextClusters.PreviousWord(text, 8));
        Assert.Equal(0, TextClusters.PreviousWord(text, 5));
        Assert.Equal(text.Length, TextClusters.NextWord(text, 10));
    }
}
