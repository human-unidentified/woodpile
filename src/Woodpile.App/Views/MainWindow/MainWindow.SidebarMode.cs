using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;

namespace Woodpile.App.Views;

public sealed partial class MainWindow
{
    private void OnMenuSidebarClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string mode } && DataContext is MainWindowViewModel viewModel)
        {
            SwitchSidebarMode(viewModel, SidebarModeText.Parse(mode));
        }
    }

    private void SwitchSidebarMode(MainWindowViewModel viewModel, SidebarMode mode)
    {
        CapturePinnedSidebarWidth(viewModel, SidebarBorder);
        viewModel.SetSidebarMode(mode);
        ApplySidebarMode(viewModel.SidebarMode);
    }

    internal void OnSidebarPinClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var next = viewModel.SidebarMode == SidebarMode.Pinned ? SidebarMode.AutoHide : SidebarMode.Pinned;
        SwitchSidebarMode(viewModel, next);
    }

    private void OnSidebarRevealClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        _sidebarOverlayOpen = !_sidebarOverlayOpen;
        ApplySidebarMode(viewModel.SidebarMode);
    }

    private void OnSidebarHoverEdgeEntered(object? sender, PointerEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.SidebarMode == SidebarMode.AutoHide)
        {
            _sidebarOverlayOpen = true;
            ApplySidebarMode(viewModel.SidebarMode);
        }
    }

    private void OnSidebarBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            _sidebarOverlayOpen = false;
            ApplySidebarMode(viewModel.SidebarMode);
        }
    }

    private void UpdateResponsiveSidebar()
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var mode = ResolveSidebarMode(viewModel.SidebarMode);
        if (_currentSidebarMode != mode)
        {
            ApplySidebarMode(viewModel.SidebarMode);
        }
    }

    private SidebarMode ResolveSidebarMode(SidebarMode mode)
    {
        if (mode != SidebarMode.Pinned)
        {
            return mode;
        }

        var width = ClientSize.Width > 0 ? ClientSize.Width : Width;
        var required = LayoutLimits.SidebarMinWidth + LayoutLimits.SplitterSize + GetMainContentMinWidth();
        return width > 0 && (width <= AutoCollapseSidebarWidth || width < required)
            ? SidebarMode.Collapsed
            : mode;
    }

    private void ApplySidebarMode(SidebarMode mode)
    {
        mode = ResolveSidebarMode(mode);
        _currentSidebarMode = mode;
        var mainMinWidth = GetMainContentMinWidth();
        // Keep three columns in every mode: removing columns leaves grid children with
        // out-of-range column indexes or spans and crashes layout.
        var columns = WorkspaceGrid.ColumnDefinitions;
        columns[1].MinWidth = 0;
        columns[1].Width = GridLength.Auto;
        columns[2].MinWidth = mainMinWidth;
        columns[2].Width = new GridLength(1, GridUnitType.Star);

        if (mode == SidebarMode.Pinned)
        {
            _sidebarOverlayOpen = false;
            var sidebarWidth = Math.Max(
                LayoutLimits.SidebarMinWidth,
                (DataContext as MainWindowViewModel)?.SidebarWidth ?? Settings.SidebarSettings.DefaultWidth);
            columns[0].MinWidth = LayoutLimits.SidebarMinWidth;
            columns[0].Width = new GridLength(sidebarWidth);
            SidebarBorder.IsVisible = true;
            SidebarBorder.Width = double.NaN;
            SidebarBorder.HorizontalAlignment = HorizontalAlignment.Stretch;
            SidebarBorder.ZIndex = 0;
            Grid.SetColumn(SidebarBorder, 0);
            Grid.SetColumnSpan(SidebarBorder, 1);
            SidebarSplitter.IsVisible = true;
            Grid.SetColumn(SidebarSplitter, 1);
            Grid.SetColumn(MainContentGrid, 2);
            SidebarRevealButton.IsVisible = false;
            SidebarHoverEdge.IsVisible = false;
            SidebarOverlayBackdrop.IsVisible = false;
            EnforceLayoutConstraints();
            return;
        }

        if (mode == SidebarMode.Collapsed)
        {
            columns[0].MinWidth = 48;
            columns[0].Width = new GridLength(48);
        }
        else
        {
            columns[0].MinWidth = 0;
            columns[0].Width = new GridLength(0);
        }

        Grid.SetColumn(MainContentGrid, 2);
        SidebarSplitter.IsVisible = false;
        SidebarRevealButton.IsVisible = mode == SidebarMode.Collapsed;
        Grid.SetColumn(SidebarRevealButton, 0);
        SidebarHoverEdge.IsVisible = mode == SidebarMode.AutoHide;

        if (_sidebarOverlayOpen)
        {
            var sidebarWidth = Math.Max(
                LayoutLimits.SidebarMinWidth,
                (DataContext as MainWindowViewModel)?.SidebarWidth ?? Settings.SidebarSettings.DefaultWidth);
            SidebarBorder.IsVisible = true;
            SidebarBorder.Width = sidebarWidth;
            SidebarBorder.HorizontalAlignment = HorizontalAlignment.Left;
            SidebarBorder.ZIndex = 5;
            Grid.SetColumn(SidebarBorder, 0);
            Grid.SetColumnSpan(SidebarBorder, 3);
            SidebarOverlayBackdrop.IsVisible = true;
        }
        else
        {
            SidebarBorder.IsVisible = false;
            SidebarBorder.ZIndex = 0;
            SidebarOverlayBackdrop.IsVisible = false;
        }

        EnforceLayoutConstraints();
    }

    private static void CapturePinnedSidebarWidth(MainWindowViewModel viewModel, Border sidebarBorder)
    {
        if (viewModel.SidebarMode == SidebarMode.Pinned && sidebarBorder.IsVisible && sidebarBorder.Bounds.Width > 0)
        {
            viewModel.SidebarWidth = Math.Max(LayoutLimits.SidebarMinWidth, sidebarBorder.Bounds.Width);
        }
    }
}
