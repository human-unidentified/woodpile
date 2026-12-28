using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Woodpile.App.Views;

public sealed partial class ToolbarButton : Button
{
    public static readonly StyledProperty<Geometry?> IconProperty =
        AvaloniaProperty.Register<ToolbarButton, Geometry?>(nameof(Icon));

    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<ToolbarButton, string?>(nameof(Label));

    public static readonly StyledProperty<string?> CountProperty =
        AvaloniaProperty.Register<ToolbarButton, string?>(nameof(Count));

    public static readonly StyledProperty<bool> HasCountProperty =
        AvaloniaProperty.Register<ToolbarButton, bool>(nameof(HasCount));

    public static readonly StyledProperty<KeyGesture?> OverflowGestureProperty =
        AvaloniaProperty.Register<ToolbarButton, KeyGesture?>(nameof(OverflowGesture));

    public ToolbarButton() => InitializeComponent();

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string? Count
    {
        get => GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }

    public bool HasCount
    {
        get => GetValue(HasCountProperty);
        set => SetValue(HasCountProperty, value);
    }

    public KeyGesture? OverflowGesture
    {
        get => GetValue(OverflowGestureProperty);
        set => SetValue(OverflowGestureProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Button);
}
