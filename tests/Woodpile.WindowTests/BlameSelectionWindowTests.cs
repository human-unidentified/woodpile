using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Woodpile.App.Controls;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class BlameSelectionWindowTests(HeadlessApp app)
{
    private static readonly string[] Sample = ["alpha beta gamma", "second line", "third", "fourth line here"];

    [Fact]
    public async Task Mouse_SelectsText_AndARightClickKeepsItAndMovesTheCurrentLine()
    {
        await RunAsync(Sample, (window, control) =>
        {
            var start = PointOf(window, control, 1, 11);
            var end = PointOf(window, control, 3, 5);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            Assert.Equal("gamma\nsecond line\nthird", control.SelectedText);
            Assert.Equal(3, control.CurrentLine);

            var inside = PointOf(window, control, 2, 2);
            window.MouseDown(inside, MouseButton.Right);
            window.MouseUp(inside, MouseButton.Right);
            Assert.Equal("gamma\nsecond line\nthird", control.SelectedText);
            Assert.Equal(2, control.CurrentLine);

            var author = new Point(20, PointOf(window, control, 1, 0).Y);
            window.MouseDown(author, MouseButton.Right);
            window.MouseUp(author, MouseButton.Right);
            Assert.Equal("gamma\nsecond line\nthird", control.SelectedText);
            Assert.Equal(1, control.CurrentLine);

            window.MouseDown(author, MouseButton.Left);
            window.MouseUp(author, MouseButton.Left);
            Assert.False(control.HasSelection);
        });
    }

    [Fact]
    public async Task Keys_SelectText_AndKeepTheBlameHomeAndEnd()
    {
        await RunAsync(Sample, (window, control) =>
        {
            control.CurrentLine = 2;
            WindowDriver.Press(window, PhysicalKey.End, RawInputModifiers.Shift);
            Assert.Equal("second line", control.SelectedText);
            WindowDriver.Press(window, PhysicalKey.Escape);
            Assert.False(control.HasSelection);

            WindowDriver.Press(window, PhysicalKey.End);
            Assert.Equal(4, control.CurrentLine);
            Assert.False(control.HasSelection);
            WindowDriver.Press(window, PhysicalKey.Home);
            Assert.Equal(1, control.CurrentLine);

            WindowDriver.Press(window, PhysicalKey.ArrowRight, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            Assert.StartsWith("alpha", control.SelectedText);
            WindowDriver.Press(window, PhysicalKey.A, WindowDriver.PlatformModifier);
            Assert.Equal(string.Join('\n', Sample), control.SelectedText);
        });
    }

    [Fact]
    public async Task LongLine_ScrollsSideways_AndTheAuthorColumnStaysInPlace()
    {
        var lines = new[] { new string('x', 400), "short" };
        await app.RunAsync(async driver =>
        {
            var (window, control) = Show(lines);
            await driver.WaitForAsync(() => control.HorizontalExtent > control.HorizontalViewport + 1);
            control.CurrentLine = 1;
            WindowDriver.Press(window, PhysicalKey.End, RawInputModifiers.Shift);
            Assert.Equal(lines[0], control.SelectedText);
            Assert.True(control.HorizontalOffset > 0);

            var author = new Point(20, control.TextSurfaceForTests
                .TranslatePoint(control.PointOfCharacterForTests(2, 0), window)!.Value.Y);
            window.MouseDown(author, MouseButton.Left);
            window.MouseUp(author, MouseButton.Left);
            Assert.False(control.HasSelection);
            Assert.Equal(2, control.CurrentLine);
            window.Close();
        });
    }

    private Task RunAsync(string[] lines, Action<Window, BlameViewControl> test) =>
        app.RunAsync(_ =>
        {
            var (window, control) = Show(lines);
            test(window, control);
            window.Close();
            return Task.CompletedTask;
        });

    private static (Window, BlameViewControl) Show(string[] lines)
    {
        var control = new BlameViewControl { DiffTypeface = new Typeface("Consolas") };
        var window = new Window { Width = 800, Height = 300, Content = control };
        window.Show();
        control.Lines = lines;
        window.UpdateLayout();
        control.Focus();
        return (window, control);
    }

    private static Point PointOf(Window window, BlameViewControl control, int line, int column) =>
        control.TextSurfaceForTests.TranslatePoint(control.PointOfCharacterForTests(line, column) + new Point(1, 0), window)!.Value;
}
