using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.App.Views;

/// <summary>A diff with its title and the Inline / Side by side switch.</summary>
public sealed partial class DiffPane : Grid
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<DiffPane, string?>(nameof(Title));

    public static readonly StyledProperty<IReadOnlyList<DiffLine>?> LinesProperty =
        AvaloniaProperty.Register<DiffPane, IReadOnlyList<DiffLine>?>(nameof(Lines));

    public static readonly StyledProperty<IReadOnlyList<ImageComparison>?> ImagesProperty =
        DiffViewControl.ImagesProperty.AddOwner<DiffPane>();

    public static readonly StyledProperty<string?> HiddenNoticeProperty =
        HiddenChangesNotice.TextProperty.AddOwner<DiffPane>();

    public static readonly StyledProperty<bool> IsCoveredProperty =
        DiffViewControl.IsCoveredProperty.AddOwner<DiffPane>();

    public static readonly StyledProperty<DiffDisplayViewModel?> DisplayProperty =
        AvaloniaProperty.Register<DiffPane, DiffDisplayViewModel?>(nameof(Display));

    public static readonly StyledProperty<LargeDiffState?> LargeDiffProperty =
        AvaloniaProperty.Register<DiffPane, LargeDiffState?>(nameof(LargeDiff));

    public static readonly StyledProperty<bool> ShowsBlameProperty =
        AvaloniaProperty.Register<DiffPane, bool>(nameof(ShowsBlame));

    public static readonly StyledProperty<bool> CanBlameProperty =
        AvaloniaProperty.Register<DiffPane, bool>(nameof(CanBlame));

    public static readonly StyledProperty<string?> BlameToolTipProperty =
        AvaloniaProperty.Register<DiffPane, string?>(nameof(BlameToolTip));

    public DiffPane() => InitializeComponent();

    public event EventHandler<RoutedEventArgs>? BlameClick;

    public bool ShowsBlame
    {
        get => GetValue(ShowsBlameProperty);
        set => SetValue(ShowsBlameProperty, value);
    }

    public bool CanBlame
    {
        get => GetValue(CanBlameProperty);
        set => SetValue(CanBlameProperty, value);
    }

    public string? BlameToolTip
    {
        get => GetValue(BlameToolTipProperty);
        set => SetValue(BlameToolTipProperty, value);
    }

    public LargeDiffState? LargeDiff
    {
        get => GetValue(LargeDiffProperty);
        set => SetValue(LargeDiffProperty, value);
    }

    public DiffDisplayViewModel? Display
    {
        get => GetValue(DisplayProperty);
        set => SetValue(DisplayProperty, value);
    }

    public bool IsCovered
    {
        get => GetValue(IsCoveredProperty);
        set => SetValue(IsCoveredProperty, value);
    }

    public string? HiddenNotice
    {
        get => GetValue(HiddenNoticeProperty);
        set => SetValue(HiddenNoticeProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public IReadOnlyList<ImageComparison>? Images
    {
        get => GetValue(ImagesProperty);
        set => SetValue(ImagesProperty, value);
    }

    public IReadOnlyList<DiffLine>? Lines
    {
        get => GetValue(LinesProperty);
        set => SetValue(LinesProperty, value);
    }

    private void OnBlameButtonClick(object? sender, RoutedEventArgs e) => BlameClick?.Invoke(this, e);

    private void OnDiffModeInlineClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        if (Display is { } display)
        {
            display.Mode = DiffViewMode.Inline;
        }
    }

    private void OnDiffModeSideBySideClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        if (Display is { } display)
        {
            display.Mode = DiffViewMode.SideBySide;
        }
    }
}
