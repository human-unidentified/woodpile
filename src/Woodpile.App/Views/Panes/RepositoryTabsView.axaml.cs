using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>The row of the repository tabs above the toolbar.</summary>
public sealed partial class RepositoryTabsView : Border
{
    private const double ButtonStep = 100;
    private const double WheelStep = 50;
    // The right margin of the last tab: bringing that tab into view stops this far from the end.
    private const double EndSlack = 4.5;

    public RepositoryTabsView()
    {
        InitializeComponent();
        TabsList.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) => UpdateScrollButtons());
        TabsList.AddHandler(PointerWheelChangedEvent, OnTabsWheel, RoutingStrategies.Tunnel);
        TabsRow.SizeChanged += (_, _) => UpdateScrollButtons();
        InitializeDrag();
    }

    private ScrollViewer? TabsScroll => TabsList.Scroll as ScrollViewer;

    protected override Type StyleKeyOverride => typeof(Border);

    internal MainWindow Owner { get; set; } = null!;

    internal void ShowTab(RepoTabViewModel tab)
    {
        // A moved tab keeps its old place until the next layout pass.
        TabsList.UpdateLayout();
        TabsList.ScrollIntoView(tab);
    }

    private void UpdateScrollButtons()
    {
        if (TabsScroll is not { } scroll)
        {
            return;
        }

        // Not the viewport: it is narrower while the buttons show, so they would never hide again.
        var overflows = scroll.Extent.Width > TabsRow.Bounds.Width + 0.5;
        if (overflows && !ScrollLeftButton.IsVisible)
        {
            // The buttons take width from the list, and that can hide the end of the selected tab.
            Dispatcher.UIThread.Post(ShowSelectedTab);
        }

        ScrollLeftButton.IsVisible = overflows;
        ScrollRightButton.IsVisible = overflows;
        ScrollLeftButton.IsEnabled = scroll.Offset.X > 0.5;
        ScrollRightButton.IsEnabled = scroll.Offset.X < scroll.Extent.Width - scroll.Viewport.Width - EndSlack;
    }

    private void ShowSelectedTab()
    {
        if (TabsList.SelectedItem is RepoTabViewModel tab)
        {
            ShowTab(tab);
        }
    }

    private void ScrollTabs(double delta)
    {
        if (TabsScroll is { } scroll)
        {
            var max = Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width);
            scroll.Offset = scroll.Offset.WithX(Math.Clamp(scroll.Offset.X + delta, 0, max));
        }
    }

    private void OnScrollLeftClick(object? sender, RoutedEventArgs e) => ScrollTabs(-ButtonStep);

    private void OnScrollRightClick(object? sender, RoutedEventArgs e) => ScrollTabs(ButtonStep);

    private void OnTabsWheel(object? sender, PointerWheelEventArgs e)
    {
        // A plain wheel does not scroll sideways in Avalonia.
        if (e.Delta.X == 0 && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            ScrollTabs(-e.Delta.Y * WheelStep);
            e.Handled = true;
        }
    }

    private void OnTabContextRequested(object? sender, ContextRequestedEventArgs e) => Owner.OnTabContextRequested(sender, e);

    private void OnTabKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is ListBoxItem row && MainWindow.IsContextMenuKey(e))
        {
            e.Handled = true;
            row.RaiseEvent(new ContextRequestedEventArgs());
        }
    }

    private void OnOpenRepositoryClick(object? sender, RoutedEventArgs e) => Owner.OnOpenRepositoryClick(sender, e);

    private async void OnCloseTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RepoTabViewModel tab } && DataContext is MainWindowViewModel viewModel)
        {
            await Owner.RunUiAsync(() => MainWindow.RequestCloseTabAsync(viewModel, tab), "Close tab");
        }
    }
}
