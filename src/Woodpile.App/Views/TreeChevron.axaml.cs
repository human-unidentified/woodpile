using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Woodpile.App.Views;

/// <summary>The button that opens and closes a folder row of a tree list. The row is an IExpandableRow.</summary>
public sealed partial class TreeChevron : Button
{
    public static readonly StyledProperty<double> IconSizeProperty =
        AvaloniaProperty.Register<TreeChevron, double>(nameof(IconSize), 10);

    public TreeChevron() => InitializeComponent();

    public double IconSize
    {
        get => GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Button);

    /// <summary>
    /// True when the event comes from a chevron. Two fast clicks on it are two toggles, so a handler
    /// of a double-click must not add a third one.
    /// </summary>
    public static bool IsSourceOf(RoutedEventArgs e) =>
        (e.Source as Visual)?.FindAncestorOfType<TreeChevron>(includeSelf: true) is not null;
}
