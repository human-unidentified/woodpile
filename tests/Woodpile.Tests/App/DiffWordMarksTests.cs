using Woodpile.App.Controls;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.App;

public sealed class DiffWordMarksTests
{
    private static readonly DiffLine[] Lines =
    [
        new(DiffLineKind.HunkHeader, null, null, "@@ -1,3 +1,4 @@"),
        Removed("var alpha = 1;"),
        Removed("var beta = 2;"),
        Added("// a new comment"),
        Added("var alpha = 10;"),
        Added("var beta = 20;"),
        new(DiffLineKind.Context, 3, 4, "}"),
        Added("var gamma = 3;"),
    ];

    [Fact]
    public void ForLine_MarksThePairOfEachLine()
    {
        var marks = Marks(Lines);

        Assert.Equal([new TextRange(12, 1)], marks.ForLine(1));
        Assert.Equal([new TextRange(11, 1)], marks.ForLine(2));
        Assert.Null(marks.ForLine(3));
        Assert.Equal([new TextRange(12, 2)], marks.ForLine(4));
        Assert.Equal([new TextRange(11, 2)], marks.ForLine(5));
        Assert.Null(marks.ForLine(6));
        Assert.Null(marks.ForLine(7));
    }

    [Fact]
    public void ForRow_GivesEachSideTheMarksOfItsLine()
    {
        var marks = Marks(Lines);

        // Rows of the block: (alpha, comment), (beta, alpha), (none, beta).
        var first = marks.ForRow(1);
        Assert.Equal([new TextRange(12, 1)], first.Left);
        Assert.Null(first.Right);
        var second = marks.ForRow(2);
        Assert.Equal([new TextRange(11, 1)], second.Left);
        Assert.Equal([new TextRange(12, 2)], second.Right);
        Assert.Equal([new TextRange(11, 2)], marks.ForRow(3).Right);
        Assert.Equal((null, null), marks.ForRow(4));
    }

    [Fact]
    public void ABlockOverTheLimit_GetsNoMarks()
    {
        var half = (ChangedWords.MaxBlockLines / 2) + 1;
        DiffLine[] lines = [.. Enumerable.Repeat(Removed("var a = 1;"), half), .. Enumerable.Repeat(Added("var a = 2;"), half)];
        var marks = Marks(lines);

        Assert.Null(marks.ForLine(0));
        Assert.Null(marks.ForLine(half));
        Assert.Null(marks.ForLine(lines.Length - 1));
        Assert.Equal((null, null), marks.ForRow(half / 2));
    }

    [Fact]
    public void Split_CutsASpanAtTheEdgesOfTheMarks()
    {
        TextRange[] marks = [new(0, 3), new(5, 2), new(9, 4), new(20, 1)];

        var pieces = DiffWordMarks.Split(new TextRange(2, 9), marks);

        Assert.Equal(
            [
                (new TextRange(2, 1), true),
                (new TextRange(3, 2), false),
                (new TextRange(5, 2), true),
                (new TextRange(7, 2), false),
                (new TextRange(9, 2), true),
            ],
            pieces);
    }

    private static DiffWordMarks Marks(IReadOnlyList<DiffLine> lines) => new(lines, SideBySideBuilder.Build(lines));

    private static DiffLine Removed(string text) => new(DiffLineKind.Removed, 1, null, text);

    private static DiffLine Added(string text) => new(DiffLineKind.Added, null, 1, text);
}
