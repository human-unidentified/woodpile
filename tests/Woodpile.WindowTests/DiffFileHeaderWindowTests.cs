using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Platform.Storage;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

/// <summary>The bar with the file name above each file of a diff of several files.</summary>
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DiffFileHeaderWindowTests(HeadlessApp app)
{
    private const string LongPath = "src/SomeCompany.SomeProduct/Features/AVeryLongFolderName/AnotherLongFolderName/Settings.cs";

    [Theory]
    [InlineData(DiffViewMode.Inline)]
    [InlineData(DiffViewMode.SideBySide)]
    public async Task HeaderRows_AreBars_WithAGapFromTheSecondOne(DiffViewMode mode) => await app.RunAsync(async driver =>
    {
        var view = CreateView(mode);
        var window = Show(driver, view);
        view.Lines = ThreeFiles();
        await driver.WaitForAsync(() => view.HasDrawnItsLines);

        foreach (var (size, bar) in new[] { (13.0, 26.0), (8.0, 24.0), (32.0, 64.0) })
        {
            view.DiffFontSize = size;
            foreach (var compact in new[] { false, true })
            {
                view.CompactLineHeight = compact;
                var headers = Headers(view);
                Assert.Equal(3, headers.Count);
                Assert.Equal(bar, view.RowHeightOf(headers[0]));
                Assert.Equal(bar + 8, view.RowHeightOf(headers[1]));
                Assert.Equal(bar + 8, view.RowHeightOf(headers[2]));
            }
        }

        await driver.WaitForAsync(() => view.DrawnHeaderNames.Contains("src/old.cs -> src/new.cs"));
        window.Close();
    });

    [Theory]
    [InlineData(DiffViewMode.Inline)]
    [InlineData(DiffViewMode.SideBySide)]
    public async Task ClicksNextToABar_HitTheirLine_AndTheBarHasNoTextSelection(DiffViewMode mode) => await app.RunAsync(async driver =>
    {
        var view = CreateView(mode);
        var window = Show(driver, view);
        var lines = ThreeFiles();
        view.Lines = lines;
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var canvas = Canvas(view);
        var headers = Headers(view);

        async Task<string?> CopyAt(int row, int times)
        {
            await window.Clipboard!.SetTextAsync("untouched");
            var x = mode == DiffViewMode.SideBySide ? (canvas.Bounds.Width / 2) + 80 : 130;
            WindowDriver.ClickAt(canvas, () => InWindow(canvas, new Point(x, view.RowTop(row) + (view.RowHeightOf(row) / 2))), times: times);
            WindowDriver.Press(window, PhysicalKey.C, WindowDriver.PlatformModifier);
            return await window.Clipboard!.TryGetTextAsync();
        }

        Assert.Equal("first of the second file", await CopyAt(headers[1] + 2, times: 3));
        Assert.Equal("last of the first file", await CopyAt(headers[1] - 1, times: 3));
        Assert.Equal("untouched", await CopyAt(headers[1], times: 3));
        Assert.Equal("untouched", await CopyAt(headers[1], times: 2));

        window.Close();
    });

    [Fact]
    public async Task LineSelection_SkipsTheBars() => await app.RunAsync(async driver =>
    {
        var view = CreateView(DiffViewMode.Inline);
        view.SelectsLines = true;
        var window = Show(driver, view);
        view.Lines = ThreeFiles();
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var canvas = Canvas(view);
        var header = Headers(view)[1];

        void ClickRow(int row) => WindowDriver.ClickAt(
            canvas, () => InWindow(canvas, new Point(130, view.RowTop(row) + view.RowHeightOf(row) - 3)));

        ClickRow(header);
        Assert.Empty(view.SelectedLineIndexes);

        ClickRow(header + 1);
        Assert.Equal([header + 1], view.SelectedLineIndexes);
        WindowDriver.Press(window, PhysicalKey.ArrowUp);
        Assert.Equal([header - 1], view.SelectedLineIndexes);
        WindowDriver.Press(window, PhysicalKey.ArrowDown);
        Assert.Equal([header + 1], view.SelectedLineIndexes);

        window.Close();
    });

    [Theory]
    [InlineData(DiffViewMode.Inline)]
    [InlineData(DiffViewMode.SideBySide)]
    public async Task ChangeArrows_GoAcrossABar_AndShowTheChange(DiffViewMode mode) => await app.RunAsync(async driver =>
    {
        var view = CreateView(mode);
        var window = Show(driver, view, height: 200);
        view.Lines = ThreeFiles();
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);

        var groups = 0;
        var headers = Headers(view);
        var files = new HashSet<int>();
        while (view.CanGoToNextChange)
        {
            view.GoToNextChange();
            var start = view.CurrentChange!.Value.Start;
            groups++;
            files.Add(headers.Count(header => header < start));
            await driver.WaitForAsync(
                () => view.RowTop(start) >= scroll.Offset.Y && view.RowTop(start + 1) <= scroll.Offset.Y + scroll.Viewport.Height,
                () => $"row {start} at {view.RowTop(start)}, offset {scroll.Offset.Y}");
        }

        Assert.Equal(3, groups);
        Assert.Equal([1, 2, 3], files.Order());
        window.Close();
    });

    [Fact]
    public async Task ALongPath_IsCutAtItsStart_AndTheTooltipShowsItWhole() => await app.RunAsync(async driver =>
    {
        var view = CreateView(DiffViewMode.Inline);
        var window = Show(driver, view, width: 360);
        view.Lines =
        [
            new DiffLine(DiffLineKind.FileHeader, null, null, LongPath),
            new DiffLine(DiffLineKind.Added, null, 1, "x"),
        ];
        await driver.WaitForAsync(() => view.DrawnHeaderNames.Count == 1);
        var shown = view.DrawnHeaderNames[0];
        Assert.StartsWith("\u2026", shown);
        Assert.EndsWith("/AnotherLongFolderName/Settings.cs", shown);
        Assert.EndsWith(shown[1..], LongPath);

        var canvas = Canvas(view);
        window.MouseMove(InWindow(canvas, new Point(40, 12)));
        await driver.WaitForAsync(() => ToolTip.GetIsOpen(canvas));
        Assert.Equal(LongPath, ToolTip.GetTip(canvas));
        window.MouseMove(InWindow(canvas, new Point(40, 40)));
        await driver.WaitForAsync(() => !ToolTip.GetIsOpen(canvas));

        // A match in the cut part has its mark on the ellipsis.
        view.OpenFind();
        view.GetVisualDescendants().OfType<DiffFindBar>().Single().FindControl<TextBox>("FindBox")!.Text = "SomeCompany";
        await driver.WaitForAsync(() => view.DrawnFindMarks.Count == 1);
        Assert.Equal(12, view.DrawnFindMarks[0].X, 0.5);

        window.Width = 1200;
        await driver.WaitForAsync(() => view.DrawnHeaderNames.SequenceEqual([LongPath]));
        window.Close();
    });

    private static List<DiffLine> ThreeFiles()
    {
        var lines = new List<DiffLine> { new(DiffLineKind.FileHeader, null, null, "src/app.cs") };
        lines.Add(new DiffLine(DiffLineKind.HunkHeader, null, null, "@@ -1,9 +1,10 @@"));
        lines.AddRange(Enumerable.Range(1, 8).Select(i => new DiffLine(DiffLineKind.Context, i, i, $"line {i}")));
        lines.Add(new DiffLine(DiffLineKind.Added, null, 9, "added to the first file"));
        lines.Add(new DiffLine(DiffLineKind.Context, 9, 10, "last of the first file"));
        lines.Add(new DiffLine(DiffLineKind.FileHeader, null, null, "src/old.cs -> src/new.cs"));
        lines.Add(new DiffLine(DiffLineKind.HunkHeader, null, null, "@@ -1,10 +1,11 @@"));
        lines.Add(new DiffLine(DiffLineKind.Context, 1, 1, "first of the second file"));
        lines.AddRange(Enumerable.Range(2, 8).Select(i => new DiffLine(DiffLineKind.Context, i, i, $"line {i}")));
        lines.Add(new DiffLine(DiffLineKind.Added, null, 10, "added to the second file"));
        lines.Add(new DiffLine(DiffLineKind.Context, 10, 11, "end"));
        lines.Add(new DiffLine(DiffLineKind.FileHeader, null, null, "logo.bin"));
        lines.Add(new DiffLine(DiffLineKind.Message, null, null, "Binary file"));
        lines.Add(new DiffLine(DiffLineKind.Removed, 1, null, "removed from the third file"));
        lines.AddRange(Enumerable.Range(2, 12).Select(i => new DiffLine(DiffLineKind.Context, i, i - 1, $"line {i}")));
        return lines;
    }

    // The same rows are file headers in both modes: a removed or added line has its own row here.
    private static List<int> Headers(DiffViewControl view)
    {
        var lines = view.Lines!;
        var rows = view.Mode == DiffViewMode.SideBySide
            ? Woodpile.Git.Ops.SideBySideBuilder.Build(lines).Select(row => row.Left?.Kind).ToList()
            : lines.Select(line => (DiffLineKind?)line.Kind).ToList();
        return Enumerable.Range(0, rows.Count).Where(row => rows[row] == DiffLineKind.FileHeader).ToList();
    }

    private static DiffViewControl CreateView(DiffViewMode mode) => new()
    {
        DiffTypeface = new Typeface(Settings.UiSettings.DefaultDiffFontFamily),
        Mode = mode,
    };

    private static Window Show(WindowDriver driver, DiffViewControl view, double width = 700, double height = 700)
    {
        var window = new Window { Width = width, Height = height, Content = view };
        window.Show(driver.Window);
        return window;
    }

    private static DiffCanvas Canvas(DiffViewControl view) => view.GetVisualDescendants().OfType<DiffCanvas>().Single();

    private static Point InWindow(Control control, Point point) =>
        control.TranslatePoint(point, WindowDriver.WindowOf(control))!.Value;
}
