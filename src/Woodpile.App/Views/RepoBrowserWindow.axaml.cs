using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed partial class RepoBrowserWindow : Window
{
    private const double DefaultTreeWidth = 280;
    private const double MinTreeWidth = 160;
    private const int CascadeStep = 32;

    private readonly Action<BrowserWindowState>? _saveState;
    private readonly int _cascadeIndex;
    private readonly bool _hasSavedPosition;
    private RepoBrowserViewModel? _viewModel;
    private PixelPoint _normalPosition;
    private Size _normalSize;
    private bool _placementReady;
    private bool _hasNormalPosition;

    public RepoBrowserWindow()
    {
        InitializeComponent();
        TreeList.AddHandler(KeyDownEvent, OnTreeKeyDown, RoutingStrategies.Tunnel);
    }

    public RepoBrowserWindow(
        RepoBrowserViewModel viewModel,
        BrowserWindowState saved,
        int cascadeIndex,
        Action<BrowserWindowState> saveState) : this()
    {
        _viewModel = viewModel;
        _saveState = saveState;
        _cascadeIndex = cascadeIndex;
        DataContext = viewModel;
        WindowFonts.Attach(this);

        Width = Math.Max(MinWidth, saved.Width ?? Width);
        Height = Math.Max(MinHeight, saved.Height ?? Height);
        _normalSize = new Size(Width, Height);
        if (saved.X is int savedX && saved.Y is int savedY)
        {
            _normalPosition = new PixelPoint(savedX + (CascadeStep * cascadeIndex), savedY + (CascadeStep * cascadeIndex));
            _hasNormalPosition = true;
        }

        BodyGrid.ColumnDefinitions[0].Width = new GridLength(Math.Max(MinTreeWidth, saved.TreeWidth > 0 ? saved.TreeWidth : DefaultTreeWidth));
        BodyGrid.ColumnDefinitions[0].MinWidth = MinTreeWidth;
        if (saved.X is int x && saved.Y is int y)
        {
            _hasSavedPosition = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(x + (CascadeStep * cascadeIndex), y + (CascadeStep * cascadeIndex));
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (saved.Maximized)
        {
            WindowState = WindowState.Maximized;
        }

        viewModel.CloseRequested += Close;
        Opened += OnOpened;
        Closing += OnClosing;
        Closed += OnClosed;
        PositionChanged += (_, _) =>
        {
            if (_placementReady && WindowState == WindowState.Normal)
            {
                _normalPosition = Position;
                _hasNormalPosition = true;
            }
        };
        Resized += (_, _) =>
        {
            if (_placementReady && WindowState == WindowState.Normal)
            {
                _normalSize = ClientSize;
            }
        };
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        var position = Position;
        if (!_hasSavedPosition && _cascadeIndex > 0)
        {
            position = new PixelPoint(position.X + (CascadeStep * _cascadeIndex), position.Y + (CascadeStep * _cascadeIndex));
        }

        if (WindowState == WindowState.Normal)
        {
            position = WindowPlacement.EnsureVisible(this, position, Width, Height);
            if (position != Position)
            {
                Position = position;
            }

            _normalPosition = Position;
            _normalSize = ClientSize;
            _hasNormalPosition = true;
        }

        _placementReady = true;
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (WindowState == WindowState.Normal)
        {
            _normalPosition = Position;
            _normalSize = ClientSize;
            _hasNormalPosition = true;
        }

        var offset = CascadeStep * _cascadeIndex;
        var treeWidth = BodyGrid.ColumnDefinitions[0].ActualWidth;
        _saveState?.Invoke(new BrowserWindowState(
            _hasNormalPosition ? _normalPosition.X - offset : null,
            _hasNormalPosition ? _normalPosition.Y - offset : null,
            _normalSize.Width,
            _normalSize.Height,
            WindowState == WindowState.Maximized,
            treeWidth > MinTreeWidth ? treeWidth : 0));
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_viewModel is { } viewModel)
        {
            viewModel.CloseRequested -= Close;
            DataContext = null;
            viewModel.Dispose();
            _viewModel = null;
        }
    }

    private async void OnChevronClick(object? sender, RoutedEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (_viewModel is { } viewModel && sender is Control { DataContext: RepoTreeRow row })
            {
                e.Handled = true;
                await viewModel.ToggleAsync(row);
            }
        }, "Browse files");
    }

    private async void OnTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (_viewModel is { } viewModel
                && !TreeChevron.IsSourceOf(e)
                && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>() is { DataContext: RepoTreeRow row })
            {
                await viewModel.ToggleAsync(row);
            }
        }, "Browse files");
    }

    private async void OnTreeKeyDown(object? sender, KeyEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (_viewModel is not { SelectedRow: { } row } viewModel || e.KeyModifiers != KeyModifiers.None)
            {
                return;
            }

            e.Handled = e.Key is Key.Left or Key.Right or Key.Enter;
            var (action, target) = TreeKeys.ActionFor(viewModel.Rows, row, e.Key);
            if (action == TreeKeyAction.Select)
            {
                viewModel.SelectedRow = target;
            }
            else if (action != TreeKeyAction.None)
            {
                await viewModel.ToggleAsync(target);
            }
        }, "Browse files");
    }

    private async void OnRefreshClick(object? sender, RoutedEventArgs e) =>
        await UiErrorBoundary.RunUiAsync(this, RefreshAsync, "Browse files");

    private async void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        await UiErrorBoundary.RunUiAsync(this, async () =>
        {
            if (e.Handled)
            {
                return;
            }

            if (e.Key == Key.W && e.KeyModifiers == Shortcuts.PlatformModifier)
            {
                e.Handled = true;
                Close();
            }
            else if (e.Key == Key.F5 && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                await RefreshAsync();
            }
        }, "Browse files");
    }

    private async Task RefreshAsync()
    {
        if (_viewModel is { } viewModel)
        {
            await viewModel.RefreshAsync();
        }
    }
}
