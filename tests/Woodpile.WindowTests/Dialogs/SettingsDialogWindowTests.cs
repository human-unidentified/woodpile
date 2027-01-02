using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SettingsDialogWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task FetchAutomaticallyCheckBox_KeyboardFocus_DrawsRoundedFocusFrame() => await app.RunAsync(async driver =>
    {
        var dialog = await OpenSettingsAsync(driver);
        try
        {
            var checkbox = dialog.GetVisualDescendants().OfType<CheckBox>()
                .Single(box => Equals(ToolTip.GetTip(box), "Background fetch of all remotes. 0 turns it off."));
            Assert.Equal("Background fetch of all remotes. 0 turns it off.", ToolTip.GetTip(checkbox));
            Assert.True(checkbox.IsChecked);
            await FocusFromKeyboardAsync(driver, checkbox);
            AssertGlyphFrame(checkbox, "NormalRectangle", 10, 8);

            WindowDriver.Press(dialog, PhysicalKey.Space);
            await driver.WaitForAsync(
                () => checkbox.IsChecked == false && checkbox.IsFocused && checkbox.Classes.Contains(":focus-visible"));
            AssertGlyphFrame(checkbox, "NormalRectangle", 10, 8);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.Close();
            }
        }
    });

    [Fact]
    public async Task SnapshotLimit_OutOfRange_ShowsTheErrorAndTurnsSaveOff() => await app.RunAsync(async driver =>
    {
        var dialog = await OpenSettingsAsync(driver);
        try
        {
            var row = dialog.GetVisualDescendants().OfType<FormRow>()
                .Single(row => row.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == "Largest file in a snapshot"));
            var number = row.GetVisualDescendants().OfType<NumericUpDown>().Single();
            var save = dialog.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault);
            await driver.WaitForAsync(() => save.IsEnabled);

            number.Text = "101";
            Assert.False(save.IsEnabled);
            Assert.Contains(
                dialog.GetVisualDescendants().OfType<TextBlock>(),
                block => block.Text == "Largest file in a snapshot must be a whole number from 1 to 100." && block.IsEffectivelyVisible);

            number.Text = "100";
            Assert.True(save.IsEnabled);
        }
        finally
        {
            dialog.Close();
        }
    });

    [Fact]
    public async Task CheckBoxRadioButtonAndToggleButton_KeyboardFocus_DrawRoundedFocusFrames() => await app.RunAsync(async driver =>
    {
        var toggle = new ToggleButton { Content = "Segmented", Classes = { "seg" } };
        var button = new Button { Content = "Button" };
        var swatch = new Button { Width = 20, Height = 20, Classes = { "swatch" } };
        var radio = new RadioButton { Content = "Option" };
        var check = new CheckBox { Content = "Maybe", IsThreeState = true, IsChecked = null };
        var empty = new CheckBox { Content = string.Empty, IsChecked = true };
        var opt = new CheckBox { Content = new TextBlock { Text = "Option" }, Classes = { "opt" } };
        var panel = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(16),
            Children = { toggle, button, swatch, radio, check, empty, opt },
        };
        var window = new Window { Width = 360, Height = 420, Content = panel };
        window.Show(driver.Window);
        try
        {
            await driver.WaitForAsync(
                () => window.IsVisible && toggle.Bounds.Width > 0 && radio.Bounds.Width > 0 && check.Bounds.Width > 0);
            window.UpdateLayout();

            await FocusFromKeyboardAsync(driver, toggle);
            AssertControlFrame(toggle, 4, 2);

            await FocusFromKeyboardAsync(driver, button);
            AssertControlFrame(button, 4, 2);
            Assert.Empty(AdornersOf(toggle));

            await FocusFromKeyboardAsync(driver, swatch);
            AssertControlFrame(swatch, 10, 8);

            await FocusFromKeyboardAsync(driver, radio);
            AssertGlyphFrame(radio, "OuterEllipse", 16, 14);
            Assert.Empty(AdornersOf(swatch));

            await FocusFromKeyboardAsync(driver, check);
            AssertGlyphFrame(check, "NormalRectangle", 10, 8);
            Assert.Empty(AdornersOf(radio));
            Assert.True(check.IsChecked is null);

            await FocusFromKeyboardAsync(driver, empty);
            AssertGlyphFrame(empty, "NormalRectangle", 10, 8);

            await FocusFromKeyboardAsync(driver, opt);
            AssertGlyphFrame(opt, "NormalRectangle", 10, 8);
        }
        finally
        {
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    });

    [Fact]
    public async Task CheckBoxLabel_Click_TogglesTheCheckBoxOnEveryPage()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "new");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 0);
            var dialog = await OpenSettingsAsync(driver);
            try
            {
                var pages = dialog.GetVisualDescendants().OfType<ListBox>().First();
                var count = 0;
                for (var page = 0; page < pages.ItemCount; page++)
                {
                    pages.SelectedIndex = page;
                    dialog.UpdateLayout();
                    foreach (var box in dialog.GetVisualDescendants().OfType<CheckBox>().ToList())
                    {
                        var row = box.FindAncestorOfType<FormRow>()!;
                        foreach (var text in LabelTexts(row))
                        {
                            var before = box.IsChecked;
                            text.BringIntoView();
                            dialog.UpdateLayout();
                            var label = (Control)text.Parent!;
                            WindowDriver.ClickAt(label, () => WindowDriver.CenterOf(text));
                            Assert.True(box.IsChecked != before, $"A click on '{text.Text}' did not toggle the check box.");
                            Assert.True(box.IsFocused);

                            WindowDriver.Press(dialog, PhysicalKey.Space);
                            await driver.WaitForAsync(() => box.IsChecked == before);

                            // Two fast clicks toggle twice, as on the box itself.
                            WindowDriver.ClickAt(label, () => WindowDriver.CenterOf(text), times: 2);
                            Assert.Equal(before, box.IsChecked);
                        }

                        count++;
                    }
                }

                Assert.Equal(11, count);
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    private static List<TextBlock> LabelTexts(FormRow row)
    {
        var grid = (Grid)row.Child!;
        return grid.Children[0].GetVisualDescendants().OfType<TextBlock>().ToList();
    }

    [Fact]
    public async Task CheckBoxFocusFrame_ScrolledOutOfViewport_IsClippedByTheViewport() => await app.RunAsync(async driver =>
    {
        var check = new CheckBox { Content = string.Empty, IsChecked = true, Margin = new Thickness(20, 8, 0, 0) };
        var filler = new Border { Height = 240, Background = Brushes.White };
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = new StackPanel { Children = { check, filler } },
        };
        Grid.SetRow(scroll, 1);
        var headerColor = Color.FromRgb(0, 200, 0);
        var header = new Border { Background = new SolidColorBrush(headerColor) };
        Grid.SetRow(header, 0);
        var footer = new Border { Background = Brushes.Blue };
        Grid.SetRow(footer, 2);
        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("50,60,90"),
            Background = Brushes.White,
            Children = { header, scroll, footer },
        };
        var window = new Window { Width = 220, Height = 200, Content = root };
        window.Show(driver.Window);
        try
        {
            await driver.WaitForAsync(() => window.IsVisible && scroll.Bounds.Height > 0 && check.Bounds.Width > 0);
            await FocusFromKeyboardAsync(driver, check);
            AssertGlyphFrame(check, "NormalRectangle", 10, 8);
            window.UpdateLayout();

            var visible = CapturePixels(window);
            var visibleOrigin = check.TranslatePoint(default, window)!.Value;
            Assert.True(IsDark(visible.At(visibleOrigin.X + 10, visibleOrigin.Y + 1)), "Top frame border is not drawn.");
            Assert.True(IsDark(visible.At(visibleOrigin.X - 5, visibleOrigin.Y + 16)), "Left frame border is clipped to the control.");

            scroll.Offset = new Vector(0, 54);
            window.UpdateLayout();
            await driver.WaitForAsync(() => Math.Abs(scroll.Offset.Y - 54) < 0.1);
            window.UpdateLayout();
            Assert.True(check.IsFocused);

            var scrolled = CapturePixels(window);
            var scrolledOrigin = check.TranslatePoint(default, window)!.Value;
            Assert.InRange(scrolledOrigin.Y + 1, 1, 45);
            Assert.True(IsColor(scrolled.At(scrolledOrigin.X + 10, scrolledOrigin.Y + 1), headerColor), "Top frame border draws over the header.");
            Assert.True(IsColor(scrolled.At(scrolledOrigin.X - 5, scrolledOrigin.Y + 16), headerColor), "Left frame border draws over the header.");
            Assert.True(IsColor(scrolled.At(scrolledOrigin.X + 10, scrolledOrigin.Y + 31), headerColor), "Bottom frame border draws over the header.");
        }
        finally
        {
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    });

    [Fact]
    public async Task GeneralTextBoxes_CenterSingleLineTextVertically() => await app.RunAsync(async driver =>
    {
        var dialog = await OpenSettingsAsync(driver);
        try
        {
            var boxes = dialog.GetVisualDescendants().OfType<TextBox>().Where(box => box.IsEffectivelyVisible).ToList();
            var editor = boxes.Single(box => box.Classes.Contains("mono"));
            var terminal = boxes.Single(box => box.PlaceholderText == "Auto");
            var gitPath = boxes.Single(box => box.PlaceholderText == "Auto-detect from PATH");
            AssertSingleLineCentered(editor);
            AssertSingleLineCentered(terminal);
            AssertSingleLineCentered(gitPath);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.Close();
            }
        }
    });

    [Fact]
    public async Task MultilineTextBox_KeepsTopAlignmentAndPadding() => await app.RunAsync(async driver =>
    {
        var single = new TextBox { Text = "code" };
        var multiline = new TextBox { AcceptsReturn = true, Text = "Line 1\nLine 2", MinHeight = 80 };
        var window = new Window
        {
            Width = 320,
            Height = 240,
            Content = new StackPanel
            {
                Spacing = 12,
                Margin = new Thickness(16),
                Children = { single, multiline },
            },
        };
        window.Show(driver.Window);
        try
        {
            await driver.WaitForAsync(
                () => window.IsVisible && single.Bounds.Height > 0 && multiline.Bounds.Height > 0);
            window.UpdateLayout();

            Assert.Equal(VerticalAlignment.Center, single.VerticalContentAlignment);
            Assert.Equal(new Thickness(10, 0, 6, 0), single.Padding);
            Assert.Equal(VerticalAlignment.Top, multiline.VerticalContentAlignment);
            Assert.True(multiline.Padding.Top > 0 && multiline.Padding.Bottom > 0);
            var presenter = multiline.GetVisualDescendants().OfType<TextPresenter>()
                .Single(presenter => presenter.Name == "PART_TextPresenter");
            var top = presenter.TranslatePoint(default, multiline)!.Value.Y;
            Assert.True(top < multiline.Bounds.Height / 3, $"Text starts at {top:0.##} in a {multiline.Bounds.Height:0.##} box.");
        }
        finally
        {
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    });

    private static async Task<SettingsDialog> OpenSettingsAsync(WindowDriver driver)
    {
        WindowDriver.Click(driver.Window.GetVisualDescendants().OfType<ToolbarButton>().Single(button => button.Label == "Settings"));
        var dialog = await driver.WaitForDialogAsync<SettingsDialog>();
        await driver.WaitForAsync(() => dialog.IsVisible && dialog.GetVisualDescendants().OfType<CheckBox>().Any());
        dialog.UpdateLayout();
        return dialog;
    }

    private static async Task FocusFromKeyboardAsync(WindowDriver driver, Control control)
    {
        Assert.True(control.Focus(NavigationMethod.Tab));
        await driver.WaitForAsync(() => control.IsFocused && control.Classes.Contains(":focus-visible"));
    }

    private const double FrameTolerance = 0.5;

    private static Border AssertFocusFrame(Control control, double outerRadius, double innerRadius)
    {
        control.UpdateLayout();
        var adorner = Assert.IsType<Border>(Assert.Single(AdornersOf(control)));
        Assert.Equal(new CornerRadius(outerRadius), adorner.CornerRadius);
        Assert.Equal(new Thickness(2), adorner.BorderThickness);
        Assert.NotNull(adorner.BorderBrush);
        var secondary = Assert.IsType<Border>(adorner.Child);
        Assert.Equal(new CornerRadius(innerRadius), secondary.CornerRadius);
        Assert.Equal(new Thickness(1), secondary.BorderThickness);
        Assert.NotNull(secondary.BorderBrush);
        return adorner;
    }

    private static void AssertControlFrame(Control control, double outerRadius, double innerRadius)
    {
        var adorner = AssertFocusFrame(control, outerRadius, innerRadius);
        var frame = BoundsIn(control, adorner);
        AssertNear(0, frame.Left, "left margin");
        AssertNear(0, frame.Top, "top margin");
        AssertNear(control.Bounds.Width, frame.Right, "right edge");
        AssertNear(control.Bounds.Height, frame.Bottom, "bottom edge");
    }

    private static void AssertGlyphFrame(Control control, string glyphName, double outerRadius, double innerRadius)
    {
        var adorner = AssertFocusFrame(control, outerRadius, innerRadius);
        Assert.False(control.ClipToBounds);
        Assert.True(AdornerLayer.GetIsClipEnabled(adorner));
        var glyph = control.GetVisualDescendants().OfType<Control>().Single(part => part.Name == glyphName);
        var frame = BoundsIn(control, adorner);
        var glyphBounds = BoundsIn(control, glyph);
        AssertNear(glyphBounds.Center.X, frame.Center.X, "center X");
        AssertNear(glyphBounds.Center.Y, frame.Center.Y, "center Y");
        var left = glyphBounds.Left - frame.Left;
        var right = frame.Right - glyphBounds.Right;
        var top = glyphBounds.Top - frame.Top;
        var bottom = frame.Bottom - glyphBounds.Bottom;
        AssertNear(left, right, "horizontal gaps");
        AssertNear(top, bottom, "vertical gaps");
        AssertNear(left, top, "horizontal and vertical gaps");
        AssertNear(6, left, "glyph gap");
        Assert.True(left > 0, $"The frame does not surround the glyph: gap {left:0.##}.");
    }

    private static Rect BoundsIn(Visual relativeTo, Visual visual)
    {
        var origin = visual.TranslatePoint(default, relativeTo)
            ?? throw new InvalidOperationException($"{visual.GetType().Name} has no transform to {relativeTo.GetType().Name}.");
        return new Rect(origin, visual.Bounds.Size);
    }

    private static void AssertNear(double expected, double actual, string what) =>
        Assert.True(
            Math.Abs(expected - actual) <= FrameTolerance,
            $"{what}: expected {expected:0.##}, actual {actual:0.##}.");

    private static FramePixels CapturePixels(Window window)
    {
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Headless rendering returned no frame.");
        using var locked = frame.Lock();
        var width = locked.Size.Width;
        var height = locked.Size.Height;
        var bytes = new byte[locked.RowBytes * height];
        Marshal.Copy(locked.Address, bytes, 0, bytes.Length);
        var scaleX = width / window.ClientSize.Width;
        var scaleY = height / window.ClientSize.Height;
        return new FramePixels(bytes, width, height, locked.RowBytes, scaleX, scaleY);
    }

    private static bool IsDark(Color color) => color.R < 40 && color.G < 40 && color.B < 40;

    private static bool IsColor(Color color, Color expected) =>
        Math.Abs(color.R - expected.R) <= 12 && Math.Abs(color.G - expected.G) <= 12 && Math.Abs(color.B - expected.B) <= 12;

    private sealed record FramePixels(byte[] Bytes, int Width, int Height, int Stride, double ScaleX, double ScaleY)
    {
        public Color At(double x, double y)
        {
            var px = Math.Clamp((int)Math.Floor(x * ScaleX), 0, Width - 1);
            var py = Math.Clamp((int)Math.Floor(y * ScaleY), 0, Height - 1);
            var i = py * Stride + px * 4;
            return Color.FromArgb(Bytes[i + 3], Bytes[i + 2], Bytes[i + 1], Bytes[i]);
        }
    }

    private static void AssertSingleLineCentered(TextBox box)
    {
        Assert.Equal(VerticalAlignment.Center, box.VerticalContentAlignment);
        Assert.Equal(new Thickness(10, 0, 6, 0), box.Padding);
        Assert.True(box.Bounds.Height > 0);
        var placeholder = box.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Name == "PART_Placeholder");
        if (string.IsNullOrEmpty(box.Text))
        {
            Assert.True(placeholder.IsVisible);
            AssertCentered(placeholder, box);
            return;
        }

        var presenter = box.GetVisualDescendants().OfType<TextPresenter>()
            .Single(presenter => presenter.Name == "PART_TextPresenter");
        Assert.False(placeholder.IsVisible);
        AssertCentered(presenter, box);
    }

    private static void AssertCentered(Control content, Control box)
    {
        var offset = content.TranslatePoint(default, box)!.Value.Y;
        var contentCenter = offset + content.Bounds.Height / 2;
        var boxCenter = box.Bounds.Height / 2;
        Assert.True(
            Math.Abs(contentCenter - boxCenter) <= 1,
            $"Content center is {contentCenter:0.##}, box center is {boxCenter:0.##}.");
    }

    private static IEnumerable<Control> AdornersOf(Control control) =>
        (AdornerLayer.GetAdornerLayer(control)?.Children ?? [])
            .Where(adorner => ReferenceEquals(AdornerLayer.GetAdornedElement(adorner), control));
}
