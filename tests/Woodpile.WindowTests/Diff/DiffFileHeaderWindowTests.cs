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

        while (view.CanGoToPreviousChange)
        {
            view.GoToPreviousChange();
            var start = view.CurrentChange!.Value.Start;
            await driver.WaitForAsync(
                () => view.RowTop(start) >= scroll.Offset.Y + (scroll.Offset.Y > 0 ? 26 : 0)
                    && view.RowTop(start + 1) <= scroll.Offset.Y + scroll.Viewport.Height,
                () => $"row {start} at {view.RowTop(start)}, offset {scroll.Offset.Y}");
        }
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

    [Theory]
    [InlineData(DiffViewMode.Inline)]
    [InlineData(DiffViewMode.SideBySide)]
    public async Task TheBarOfTheFileAtTheTop_Stays_AndTheNextOnePushesItOut(DiffViewMode mode) => await app.RunAsync(async driver =>
    {
        var view = CreateView(mode);
        var window = Show(driver, view, height: 200);
        view.Lines = ThreeFiles();
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);
        var headers = Headers(view);
        var next = view.RowTop(headers[1]);

        async Task AssertStickyAt(double offset, (int Row, double Top)? expected)
        {
            scroll.Offset = new Vector(0, offset);
            await driver.WaitForAsync(
                () => Math.Abs(scroll.Offset.Y - offset) < 0.01 && Same(view.DrawnStickyHeader, expected),
                () => $"offset {scroll.Offset.Y}, sticky {view.DrawnStickyHeader}, expected {expected} at {offset}");
        }

        await AssertStickyAt(0, null);
        await AssertStickyAt(5, (headers[0], 0));
        await AssertStickyAt(next / 2, (headers[0], 0));
        await AssertStickyAt(next - 26, (headers[0], 0));
        await AssertStickyAt(next - 16, (headers[0], -10));
        await AssertStickyAt(next - 1, (headers[0], -25));
        // The gap of the second file, and then its own bar.
        await AssertStickyAt(next, null);
        await AssertStickyAt(next + 8, null);
        await AssertStickyAt(next + 9, (headers[1], 0));
        await AssertStickyAt(view.RowTop(headers[2]) + 30, (headers[2], 0));
        await AssertStickyAt(0, null);
        window.Close();
    });

    [Fact]
    public async Task TheUpKey_NeverPutsTheSelectedLineUnderTheStickyBar() => await app.RunAsync(async driver =>
    {
        var view = CreateView(DiffViewMode.Inline);
        view.SelectsLines = true;
        var window = Show(driver, view, height: 200);
        view.Lines = ThreeFiles();
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);
        Canvas(view).Focus();
        var headers = Headers(view);

        // The first Up takes the last row and shows it.
        WindowDriver.Press(window, PhysicalKey.ArrowUp);
        while (view.SelectedLineIndexes[0] > 1)
        {
            WindowDriver.Press(window, PhysicalKey.ArrowUp);
            var row = view.SelectedLineIndexes[0];
            Assert.DoesNotContain(row, headers);
            var barHeight = scroll.Offset.Y > 0 ? 26 : 0;
            Assert.True(
                view.RowTop(row) >= scroll.Offset.Y + barHeight - 0.01 || view.RowTop(row - 1) <= scroll.Offset.Y,
                $"row {row} at {view.RowTop(row)} is under the bar at offset {scroll.Offset.Y}");
            Assert.True(view.RowTop(row) + view.RowHeightOf(row) <= scroll.Offset.Y + scroll.Viewport.Height + 0.01);
        }

        window.Close();
    });

    [Theory]
    [InlineData(DiffViewMode.Inline)]
    [InlineData(DiffViewMode.SideBySide)]
    public async Task TheStickyBar_TakesTheClick_AndShowsTheWholePath(DiffViewMode mode) => await app.RunAsync(async driver =>
    {
        var view = CreateView(mode);
        var window = Show(driver, view, height: 200);
        view.Lines = ThreeFiles();
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);
        var canvas = Canvas(view);
        scroll.Offset = new Vector(0, 100);
        await driver.WaitForAsync(() => view.DrawnStickyHeader is not null);

        await window.Clipboard!.SetTextAsync("untouched");
        WindowDriver.ClickAt(canvas, () => InWindow(canvas, new Point(130, scroll.Offset.Y + 13)), times: 3);
        WindowDriver.Press(window, PhysicalKey.C, WindowDriver.PlatformModifier);
        Assert.Equal("untouched", await window.Clipboard!.TryGetTextAsync());

        view.SelectsLines = true;
        view.Mode = DiffViewMode.Inline;
        await driver.WaitForAsync(() => view.DrawnStickyHeader is not null);
        WindowDriver.ClickAt(canvas, () => InWindow(canvas, new Point(130, scroll.Offset.Y + 13)));
        Assert.Empty(view.SelectedLineIndexes);

        window.MouseMove(InWindow(canvas, new Point(30, scroll.Offset.Y + 13)));
        await driver.WaitForAsync(() => ToolTip.GetIsOpen(canvas));
        Assert.Equal("src/app.cs", ToolTip.GetTip(canvas));
        window.Close();
    });

    [Fact]
    public async Task PageKeys_AndTheSearch_DoNotHideARowUnderTheStickyBar() => await app.RunAsync(async driver =>
    {
        var view = CreateView(DiffViewMode.Inline);
        var window = Show(driver, view, height: 200);
        view.Lines = ThreeFiles();
        await driver.WaitForAsync(() => view.HasDrawnItsLines);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);
        Canvas(view).Focus();
        var page = scroll.Viewport.Height - 26;

        WindowDriver.Press(window, PhysicalKey.PageDown);
        Assert.Equal(page, scroll.Offset.Y, 0.5);
        WindowDriver.Press(window, PhysicalKey.PageDown);
        Assert.Equal(2 * page, scroll.Offset.Y, 0.5);
        WindowDriver.Press(window, PhysicalKey.PageUp);
        Assert.Equal(page, scroll.Offset.Y, 0.5);

        // A match above the view comes to the top, below the bar.
        scroll.Offset = new Vector(0, scroll.Extent.Height);
        view.OpenFind();
        view.GetVisualDescendants().OfType<DiffFindBar>().Single().FindControl<TextBox>("FindBox")!.Text = "line 5";
        var match = view.Lines!.ToList().FindIndex(line => line.Text == "line 5");
        await driver.WaitForAsync(
            () => Math.Abs(view.RowTop(match) - scroll.Offset.Y - 26) < 0.5,
            () => $"row at {view.RowTop(match)}, offset {scroll.Offset.Y}");
        window.Close();
    });

    private static bool Same((int Row, double Top)? actual, (int Row, double Top)? expected) =>
        actual is { } a && expected is { } e
            ? a.Row == e.Row && Math.Abs(a.Top - e.Top) < 0.01
            : actual is null && expected is null;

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
