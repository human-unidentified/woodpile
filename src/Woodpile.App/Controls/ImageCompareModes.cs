using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Controls;

/// <summary>The 2-up, Swipe and Onion skin views of one changed picture, in the grid of its two versions.</summary>
internal sealed class ImageCompareModes
{
    private readonly Image _before;
    private readonly Image _after;
    private readonly ImageOverlay _overlay = new();
    private readonly Border _frame;
    private readonly Slider _slider;
    private readonly Border _switch;
    private readonly List<(ToggleButton Button, ImageDiffMode Mode)> _buttons = [];

    public ImageCompareModes(Grid grid, Image before, Image after, Action<ImageDiffMode> choose)
    {
        _before = before;
        _after = after;
        _frame = new Border
        {
            Child = _overlay,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
        };
        _frame.Classes.Add("imageFrame");

        _slider = new Slider { Minimum = 0, Maximum = 100, Value = 50, SmallChange = 5, LargeChange = 25, IsVisible = false };
        _slider.Classes.Add("imageSlider");
        _overlay.Position = _slider.Value / 100;
        _slider.ValueChanged += (_, e) => _overlay.Position = e.NewValue / 100;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Classes.Add("segments");
        AddButton(buttons, "2-up", ImageDiffMode.TwoUp, "Show the two versions side by side", choose);
        AddButton(buttons, "Swipe", ImageDiffMode.Swipe, "Move a line between the old and the new version", choose);
        AddButton(buttons, "Onion skin", ImageDiffMode.OnionSkin, "Fade the new version over the old one", choose);
        _switch = new Border { Child = buttons, HorizontalAlignment = HorizontalAlignment.Center, IsVisible = false };
        _switch.Classes.Add("seg");

        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        foreach (var (control, row) in new (Control, int)[] { (_frame, 2), (_slider, 4), (_switch, 5) })
        {
            Grid.SetRow(control, row);
            Grid.SetColumnSpan(control, 2);
            grid.Children.Add(control);
        }
    }

    /// <summary>Shows the mode when both pictures are decoded, else only the pictures that are.</summary>
    public void Show(ImageDiffMode mode)
    {
        if (_before.Source is not Bitmap before || _after.Source is not Bitmap after)
        {
            return;
        }

        _overlay.SetPictures(before, after);
        _overlay.Mode = mode;
        var isOverlay = mode != ImageDiffMode.TwoUp;
        ((Control)_before.Parent!).IsVisible = !isOverlay;
        ((Control)_after.Parent!).IsVisible = !isOverlay;
        _frame.IsVisible = isOverlay;
        _slider.IsVisible = isOverlay;
        _switch.IsVisible = true;
        var name = mode == ImageDiffMode.OnionSkin ? "Opacity of the new version" : "Swipe position";
        AutomationProperties.SetName(_slider, name);
        ToolTip.SetTip(_slider, name);
        foreach (var (button, buttonMode) in _buttons)
        {
            button.IsChecked = buttonMode == mode;
        }
    }

    private void AddButton(Panel panel, string text, ImageDiffMode mode, string tip, Action<ImageDiffMode> choose)
    {
        var button = new ToggleButton { Content = text };
        button.Classes.Add("seg");
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => choose(mode);
        _buttons.Add((button, mode));
        panel.Children.Add(button);
    }
}
