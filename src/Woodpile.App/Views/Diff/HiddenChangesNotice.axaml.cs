using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>Says that the ignore options hide changes of a diff, and offers to show them.</summary>
public sealed partial class HiddenChangesNotice : Border
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<HiddenChangesNotice, string?>(nameof(Text));

    public static readonly StyledProperty<DiffDisplayViewModel?> DisplayProperty =
        AvaloniaProperty.Register<HiddenChangesNotice, DiffDisplayViewModel?>(nameof(Display));

    public HiddenChangesNotice() => InitializeComponent();

    public DiffDisplayViewModel? Display
    {
        get => GetValue(DisplayProperty);
        set => SetValue(DisplayProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private void OnShowClick(object? sender, RoutedEventArgs e) => Display?.ShowHiddenChanges();
}
