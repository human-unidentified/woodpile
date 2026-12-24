using Avalonia;
using Avalonia.Controls;
using Woodpile.App.Controls;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DiffViewMarksWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task MarkAfterATab_IsWhereItIsAfterSpaces() => await app.RunAsync(async driver =>
    {
        var view = Show(driver);

        var spaces = await MarksAsync(driver, view, "    x = count + 1;", "    x = total + 1;");
        var tab = await MarksAsync(driver, view, "\tx = count + 1;", "\tx = total + 1;");

        Assert.Equal(2, spaces.Count);
        Assert.Equal(spaces, tab);
        Assert.All(tab, mark => Assert.True(mark.X > 0 && mark.Width > 0));
    });

    [Fact]
    public async Task MarkAfterALineSeparator_IsNotDrawnOverTheFirstLine() => await app.RunAsync(async driver =>
    {
        var view = Show(driver);

        var marks = await MarksAsync(driver, view, "same text \u2028 count", "same text \u2028 total");

        Assert.Empty(marks);
    });

    [Fact]
    public async Task LongLineWithManyChanges_HasABoundedNumberOfMarks() => await app.RunAsync(async driver =>
    {
        var view = Show(driver);
        string Line(string word) => string.Concat(Enumerable.Repeat($"same {word}; ", 60));

        var marks = await MarksAsync(driver, view, Line("aa"), Line("bb"));

        Assert.InRange(marks.Count, 2, 2 * ChangedWords.MaxMarksPerLine);
    });

    private static DiffViewControl Show(WindowDriver driver)
    {
        var view = new DiffViewControl();
        new Window { Width = 600, Height = 300, Content = view }.Show(driver.Window);
        return view;
    }

    private static async Task<IReadOnlyList<Rect>> MarksAsync(
        WindowDriver driver,
        DiffViewControl view,
        string oldLine,
        string newLine)
    {
        view.Lines =
        [
            new DiffLine(DiffLineKind.Removed, 1, null, oldLine),
            new DiffLine(DiffLineKind.Added, null, 1, newLine),
        ];
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        return view.DrawnWordMarks;
    }
}
