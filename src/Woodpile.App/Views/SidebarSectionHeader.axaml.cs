using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class SidebarSectionHeader : Button
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<SidebarSectionHeader, string?>(nameof(Title));

    public static readonly StyledProperty<string?> CountProperty =
        AvaloniaProperty.Register<SidebarSectionHeader, string?>(nameof(Count));

    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<SidebarSectionHeader, bool>(nameof(IsExpanded));

    public SidebarSectionHeader() => InitializeComponent();

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Count
    {
        get => GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }

    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Button);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty || change.Property == CountProperty || change.Property == IsExpandedProperty)
        {
            UpdateHint();
        }
    }

    private void UpdateHint()
    {
        var hint = SidebarHints.SectionHeaderHint(Title ?? string.Empty, Count, IsExpanded);
        ToolTip.SetTip(this, hint);
        AutomationProperties.SetName(this, hint);
    }
}
