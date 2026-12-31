using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Woodpile.App.Controls;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ContentsSelectionWindowTests(HeadlessApp app)
{
    private static readonly string[] Sample = ["alpha beta gamma", "second line", "third", "fourth line here"];

    [Fact]
    public async Task Drag_SelectsInOneLine_AndOverLinesInBothDirections()
    {
        await RunAsync(Sample, (window, control) =>
        {
            Drag(window, control, (1, 6), (1, 10));
            Assert.Equal("beta", control.SelectedText);
            Drag(window, control, (1, 11), (3, 5));
            Assert.Equal("gamma\nsecond line\nthird", control.SelectedText);
            Assert.Equal(3, control.CurrentLine);
            Drag(window, control, (3, 5), (1, 11));
            Assert.Equal("gamma\nsecond line\nthird", control.SelectedText);
            Assert.Equal(1, control.CurrentLine);
            Click(window, control, 2, 3);
            Assert.False(control.HasSelection);
            Assert.Equal(2, control.CurrentLine);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task DoubleTripleAndShiftClick_SelectWordLineAndRange()
    {
        await RunAsync(Sample, (window, control) =>
        {
            Click(window, control, 1, 8, times: 2);
            Assert.Equal("beta", control.SelectedText);
            Click(window, control, 2, 2, times: 3);
            Assert.Equal("second line", control.SelectedText);
            Click(window, control, 3, 0);
            Click(window, control, 4, 6, RawInputModifiers.Shift);
            Assert.Equal("third\nfourth", control.SelectedText);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Keys_MoveTheCaretAndSelect()
    {
        await RunAsync(Sample, (window, control) =>
        {
            Click(window, control, 2, 0);
            var shift = RawInputModifiers.Shift;
            var command = WindowDriver.PlatformModifier;
            Press(window, PhysicalKey.ArrowRight, shift);
            Press(window, PhysicalKey.ArrowRight, shift);
            Assert.Equal("se", control.SelectedText);
            Press(window, PhysicalKey.ArrowRight, shift | command);
            Assert.Equal("second ", control.SelectedText);
            Press(window, PhysicalKey.End, shift);
            Assert.Equal("second line", control.SelectedText);
            Press(window, PhysicalKey.Home, shift);
            Assert.False(control.HasSelection);
            Press(window, PhysicalKey.ArrowDown, shift);
            Assert.Equal("second line\n", control.SelectedText);
            Press(window, PhysicalKey.Escape);
            Assert.False(control.HasSelection);
            Press(window, PhysicalKey.End);
            Assert.Equal(3, control.CurrentLine);
            Press(window, PhysicalKey.ArrowRight);
            Assert.Equal(4, control.CurrentLine);
            Press(window, PhysicalKey.Home, command);
            Assert.Equal(1, control.CurrentLine);
            Press(window, PhysicalKey.End, command | shift);
            Assert.Equal(4, control.CurrentLine);
            Assert.Equal(string.Join('\n', Sample), control.SelectedText);
            Press(window, PhysicalKey.ArrowLeft);
            Assert.False(control.HasSelection);
            Assert.Equal(1, control.CurrentLine);
            Press(window, PhysicalKey.A, command);
            Assert.Equal(string.Join('\n', Sample), control.SelectedText);
            control.ScrollToMatch(2, 0, 3);
            Assert.False(control.HasSelection);
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData("Consolas")]
    [InlineData("Arial")]
    public async Task SelectedText_IsTheSourceText_ForEmojiMarksBidiAndTabs(string font)
    {
        const string line = "a\tb \U0001F469\u200D\U0001F4BB e\u0301 \u05E9\u05DC\u05D5\u05DD abc\t\u0001z";
        await RunAsync([line, "next"], (window, control) =>
        {
            Click(window, control, 1, 0);
            Press(window, PhysicalKey.End, RawInputModifiers.Shift);
            Assert.Equal(line, control.SelectedText);
            Click(window, control, 1, 0);
            var steps = 0;
            var copied = "";
            while (copied != line && steps++ < line.Length)
            {
                Press(window, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
                Assert.StartsWith(control.SelectedText, line);
                Assert.False(char.IsHighSurrogate(control.SelectedText[^1]));
                copied = control.SelectedText;
            }

            Assert.Equal(line, copied);
            Assert.True(steps < line.Length - 4, "A grapheme cluster takes one step.");
            Click(window, control, 1, line.IndexOf('e', StringComparison.Ordinal), times: 2);
            Assert.Equal("e\u0301", control.SelectedText);
            Drag(window, control, (1, 0), (2, 4));
            Assert.Equal(line + "\nnext", control.SelectedText);
            using var bitmap = new RenderTargetBitmap(new PixelSize(600, 300));
            bitmap.Render(control);
            Assert.False(control.HasLayoutError);
            return Task.CompletedTask;
        }, font);
    }

    [Fact]
    public async Task PixelLayout_GivesPositionsAndRangesForTabsAndBidi()
    {
        await app.RunAsync(_ =>
        {
            const string line = "ab\t\u05E9\u05DC\u05D5\u05DD cd";
            var layout = new ContentsLineLayout(line, new ContentsTextMeasurer(new Typeface("Arial"), 13));
            // The Hebrew run starts at index 3, where one index has two places on the screen.
            for (var index = 0; index < 3; index++)
            {
                layout.GetRangePixels(index, 0, out var x, out var unused);
                Assert.Equal(index, layout.CharacterAtPixel(x + 0.5, nearestEdge: true));
            }

            var ranges = new List<(double Left, double Right)>();
            layout.GetSelectionRects(0, line.Length, ranges);
            var all = Assert.Single(ranges);
            Assert.Equal(layout.Width, all.Right - all.Left, 1.0);
            layout.GetSelectionRects(1, 5, ranges);
            Assert.Equal(2, ranges.Count);
            Assert.True(ranges[0].Right < ranges[1].Left);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task DragOutsideTheView_ScrollsAndExtends()
    {
        var lines = Enumerable.Range(0, 200).Select(i => $"line {i} " + new string('x', 300)).ToArray();
        await app.RunAsync(async driver =>
        {
            var (window, control) = Show(lines, "Consolas");
            var from = PointOf(window, control, 1, 0);
            var outside = control.TranslatePoint(new Point(control.Bounds.Width + 30, control.Bounds.Height + 30), window)!.Value;
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(outside, RawInputModifiers.LeftMouseButton);
            await driver.WaitForAsync(() =>
                control.ScrollViewerForTests.Offset is { X: > 100, Y: > 100 } && control.CurrentLine > 25);
            window.MouseUp(outside, MouseButton.Left);
            Assert.StartsWith(lines[0] + "\n" + lines[1], control.SelectedText);
            window.Close();
        });
    }

    private Task RunAsync(string[] lines, Func<Window, BlameViewControl, Task> test, string font = "Consolas") =>
        app.RunAsync(async _ =>
        {
            var (window, control) = Show(lines, font);
            await test(window, control);
            window.Close();
        });

    private static (Window, BlameViewControl) Show(string[] lines, string font)
    {
        var control = new BlameViewControl { ShowAuthorColumn = false, DiffTypeface = new Typeface(font) };
        var window = new Window { Width = 600, Height = 300, Content = control };
        window.Show();
        control.Lines = lines;
        window.UpdateLayout();
        control.Focus();
        return (window, control);
    }

    private static Point PointOf(Window window, BlameViewControl control, int line, int column) =>
        control.TextSurfaceForTests.TranslatePoint(control.PointOfCharacterForTests(line, column) + new Point(1, 0), window)!.Value;

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None) =>
        WindowDriver.Press(window, key, modifiers);

    private static void Click(
        Window window, BlameViewControl control, int line, int column,
        RawInputModifiers modifiers = RawInputModifiers.None, int times = 1)
    {
        var point = PointOf(window, control, line, column);
        window.MouseMove(point);
        for (var i = 0; i < times; i++)
        {
            window.MouseDown(point, MouseButton.Left, modifiers);
            window.MouseUp(point, MouseButton.Left, modifiers);
        }
    }

    private static void Drag(Window window, BlameViewControl control, (int Line, int Column) from, (int Line, int Column) to)
    {
        var start = PointOf(window, control, from.Line, from.Column);
        var end = PointOf(window, control, to.Line, to.Column);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
    }
}
