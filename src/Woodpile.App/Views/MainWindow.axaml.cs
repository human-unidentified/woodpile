using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.Core.Git;
using Woodpile.Core.Infra;
using Woodpile.Core.Model;
using Woodpile.Core.Ops;

namespace Woodpile.App.Views;

public sealed partial class MainWindow : Window
{
    private const double HistoryDescriptionMinWidth = 96;
    private const double HistoryCellHorizontalPadding = 16;
    private const double HistoryGraphMinWidth = 60;
    private const double HistoryGraphMaxWidth = 272;
    private const double HistoryAuthorMinWidth = 60;
    private const double HistoryDateMinWidth = 48;
    private const double HistoryCommitMinWidth = 60;
    private const double AutoCollapseSidebarWidth = 900;
    private const double HistoryRowBaseHeight = 28;
    private const double HistoryRowCompactBaseHeight = 48;
    private const double CommandLogMinHeight = 230;
    // One sidebar list row (Button.it) is 28 px high; keep at least four rows visible and show short lists whole.
    private const double SidebarListRowHeight = 28;
    private const int SidebarListMinRows = 4;
    private const int SidebarListFullRows = 8;
    private const double SidebarWorktreesMaxHeightRatio = 0.4;
    // The Files label and one file row stay visible below the commit header.
    private const double FilesChromeHeight = 56;
    private const double BottomCommitHeaderMaxHeightRatio = 0.45;

    private string _currentLayout = "Bottom";
    private bool _offDetailsOpen;
    private bool _sidebarOverlayOpen;
    private bool _layoutApplied;
    private bool _settingsApplied;
    private bool _enforcingConstraints;
    private bool _skipSessionSaveOnClose;
    private string _currentSidebarMode = string.Empty;
    private bool _placementInitialized;
    private PixelPoint? _pendingPosition;
    private PixelPoint _normalPosition;
    private Size _normalSize;
    private double _pendingSidebarScrollOffset;
    private bool _restoreSidebarScroll;
    private bool _sidebarReady;
    private readonly IPlatformShell _platformShell = new PlatformShell();
    private readonly DispatcherTimer _branchClickTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private BranchItem? _pendingBranchClick;
    private RepoTabViewModel? _pendingBranchTab;
    private RepoTabViewModel? _historySelectionTab;
    private bool _syncingHistorySelection;
    private bool _syncingChangeSelection;
    private bool _historyGraphDragMoved;
    private int _quietStatusVersion;
    private double _commandLogHeight = CommandLogMinHeight;
    private Control? _focusBeforeProgress;
    private bool _scrollProgressLogToEnd;
    private string _settingsPage = "General";

    public MainWindow()
    {
        InitializeComponent();
        _branchClickTimer.Tick += OnBranchClickTimerTick;
        ProgressOverlay.PropertyChanged += OnProgressOverlayPropertyChanged;
        ProgressCancelButton.PropertyChanged += OnProgressCancelButtonPropertyChanged;
        ProgressLogBox.TextChanged += (_, _) => _scrollProgressLogToEnd = true;
        ProgressLogBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && ProgressLogBox.IsVisible)
            {
                _scrollProgressLogToEnd = true;
            }
        };
        ProgressLogBox.LayoutUpdated += (_, _) => ScrollProgressLogToEndOnLayout();
        AddHandler(InputElement.KeyDownEvent, OnWindowTunnelKeyDown, RoutingStrategies.Tunnel);
        SidebarBorder.AddHandler(InputElement.KeyDownEvent, OnSidebarKeyDown, RoutingStrategies.Tunnel);
        HistoryList.AddHandler(InputElement.KeyDownEvent, OnHistoryKeyDown, RoutingStrategies.Tunnel);
        StagedChangesList.AddHandler(InputElement.KeyDownEvent, OnChangesListKeyDown, RoutingStrategies.Tunnel);
        UnstagedChangesList.AddHandler(InputElement.KeyDownEvent, OnChangesListKeyDown, RoutingStrategies.Tunnel);
        CommitFilesList.AddHandler(InputElement.KeyDownEvent, OnCommitFilesKeyDown, RoutingStrategies.Tunnel);
        CommitMessageBox.AddHandler(InputElement.KeyDownEvent, OnCommitMessageKeyDown, RoutingStrategies.Tunnel);
        if (Shortcuts.IsMacOS)
        {
            ApplyPlatformMenuGestures(MainMenu.Items);
            if (StatusLayoutButton.Flyout is MenuFlyout layoutFlyout)
            {
                ApplyPlatformMenuGestures(layoutFlyout.Items);
            }
        }
        DetailsPlaceholderHint.Text = Shortcuts.Format("Ctrl+click a second commit to compare two commits");

        ToolTip.SetTip(BranchButton, Shortcuts.Format("Switch branch or create a new one (Ctrl+Shift+B)"));
        ToolTip.SetTip(SidebarPinButton, Shortcuts.Format("Toggle sidebar pin (Ctrl+B)"));
        WorkspaceGrid.SizeChanged += (_, _) => EnforceLayoutConstraints();
        MainContentGrid.SizeChanged += (_, _) => EnforceLayoutConstraints();
        DetailsInnerGrid.SizeChanged += (_, _) => EnforceLayoutConstraints();
        ChangesGrid.SizeChanged += (_, _) => EnforceLayoutConstraints();
        DetailsBorder.SizeChanged += (_, _) => UpdateCommitHeaderMaxHeight();
        FileHistoryGrid.SizeChanged += (_, _) => EnforceLayoutConstraints();
        WorkspaceGrid.LayoutUpdated += (_, _) => EnforceLayoutConstraints();
        MainContentGrid.LayoutUpdated += (_, _) => EnforceLayoutConstraints();
        DetailsInnerGrid.LayoutUpdated += (_, _) => EnforceLayoutConstraints();
        ChangesGrid.LayoutUpdated += (_, _) => EnforceLayoutConstraints();
        FileHistoryGrid.LayoutUpdated += (_, _) => EnforceLayoutConstraints();
        CommitHeaderBorder.SizeChanged += (_, _) => EnforceLayoutConstraints();
        Opened += OnWindowOpened;
        Closing += (_, _) =>
        {
            if (DataContext is MainWindowViewModel viewModel)
            {
                foreach (var tab in viewModel.Tabs)
                {
                    tab.Progress.Cancel();
                }
            }

            if (!_skipSessionSaveOnClose)
            {
                SaveSessionState();
            }
        };
        SidebarScrollViewer.LayoutUpdated += (_, _) => TryRestoreSidebarScroll();
        SidebarScrollViewer.SizeChanged += (_, _) => UpdateSidebarLayout();
        SidebarContentGrid.LayoutUpdated += (_, _) => UpdateSidebarLayout();
        PositionChanged += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (_placementInitialized && WindowState == WindowState.Normal)
            {
                _normalPosition = Position;
            }
        });
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty
                && e.GetOldValue<WindowState>() == WindowState.Maximized
                && e.GetNewValue<WindowState>() == WindowState.Normal)
            {
                RestoreNormalWindowPlacement();
            }
        };
        Resized += (_, _) =>
        {
            if (WindowState != WindowState.Minimized)
            {
                UpdateResponsiveSidebar();
                if (DataContext is MainWindowViewModel resizeViewModel && resizeViewModel.IsCommandLogVisible)
                {
                    var currentHeight = RootGrid.RowDefinitions[5].ActualHeight;
                    if (currentHeight > 0)
                    {
                        _commandLogHeight = currentHeight;
                    }

                    ApplyCommandLogRow(true);
                }
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (_placementInitialized && WindowState == WindowState.Normal)
                {
                    _normalSize = ClientSize;
                }
            });
        };
    }

    public MainWindow(MainWindowViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        AttachHistorySelectionSync(viewModel.ActiveTab);
        ApplyLoadedSettings(viewModel);
        UpdateWindowTitle(viewModel);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.ActiveTab)
            && DataContext is MainWindowViewModel viewModel)
        {
            AttachHistorySelectionSync(viewModel.ActiveTab);
            UpdateWindowTitle(viewModel);
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.IsCommandLogVisible)
            && DataContext is MainWindowViewModel logViewModel)
        {
            ApplyCommandLogRow(logViewModel.IsCommandLogVisible);
        }
        else if (e.PropertyName is nameof(MainWindowViewModel.SidebarBranchesExpanded)
            or nameof(MainWindowViewModel.SidebarRemotesExpanded)
            or nameof(MainWindowViewModel.SidebarTagsExpanded))
        {
            UpdateSidebarLayout();
        }
    }

    private void UpdateWindowTitle(MainWindowViewModel viewModel)
    {
        Title = viewModel.ActiveTab is { } tab ? $"{tab.Title} — Woodpile" : "Woodpile";
    }

    private void AttachHistorySelectionSync(RepoTabViewModel? tab)
    {
        if (ReferenceEquals(_historySelectionTab, tab))
        {
            return;
        }

        if (_historySelectionTab is not null)
        {
            _historySelectionTab.PropertyChanged -= OnActiveTabPropertyChanged;
            _historySelectionTab.StatusApplied -= OnActiveTabStatusApplied;
            _historySelectionTab.SidebarFilterApplied -= OnActiveTabSidebarFilterApplied;
        }

        _historySelectionTab = tab;
        if (tab is not null)
        {
            tab.PropertyChanged += OnActiveTabPropertyChanged;
            tab.StatusApplied += OnActiveTabStatusApplied;
            tab.SidebarFilterApplied += OnActiveTabSidebarFilterApplied;
            ApplyGraphColumnWidth(tab);
        }

        ApplyOverlayEnabledState(tab);
        Dispatcher.UIThread.Post(SyncHistorySelectionFromViewModel);
    }

    private void OnActiveTabStatusApplied()
    {
        if (_historySelectionTab is { } tab)
        {
            RestoreChangeSelection(tab);
        }
    }

    private void OnActiveTabSidebarFilterApplied()
    {
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var list in new[] { LocalBranchesList, RemoteBranchesList, TagsList })
            {
                var scrollViewer = list.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
                if (scrollViewer is not null && scrollViewer.Offset.Y != 0)
                {
                    scrollViewer.Offset = new Vector(scrollViewer.Offset.X, 0);
                }
            }
        });
    }

    private void RestoreChangeSelection(RepoTabViewModel tab)
    {
        if (DataContext is not MainWindowViewModel viewModel || !ReferenceEquals(viewModel.ActiveTab, tab))
        {
            return;
        }

        _syncingChangeSelection = true;
        try
        {
            StagedChangesList.UnselectAll();
            UnstagedChangesList.UnselectAll();
            if (tab.SelectedChange is not { } selected)
            {
                tab.SelectedChangeCount = 0;
                tab.SelectedChangesAllUntracked = false;
                return;
            }

            var list = selected.IsStaged ? StagedChangesList : UnstagedChangesList;
            var target = list.Items
                .OfType<FileChangeItem>()
                .FirstOrDefault(item => string.Equals(item.Path, selected.Path, StringComparison.Ordinal));
            if (target is not null)
            {
                list.SelectedItem = target;
                tab.SelectedChangeCount = 1;
                tab.SelectedChangesAllUntracked = target.Status == '?';
            }
            else
            {
                tab.SelectedChangeCount = 0;
                tab.SelectedChangesAllUntracked = false;
            }
        }
        finally
        {
            _syncingChangeSelection = false;
        }
    }

    private void OnActiveTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RepoTabViewModel.SelectedCommit))
        {
            SyncHistorySelectionFromViewModel();
        }
        else if (e.PropertyName == nameof(RepoTabViewModel.HistoryItems))
        {
            Dispatcher.UIThread.Post(SyncHistorySelectionFromViewModel);
        }
        else if (e.PropertyName == nameof(RepoTabViewModel.MaxGraphLane))
        {
            ApplyGraphColumnWidth(sender as RepoTabViewModel);
        }
        else if (e.PropertyName is nameof(RepoTabViewModel.IsChangesView) or nameof(RepoTabViewModel.IsFileHistoryView))
        {
            ApplyOverlayEnabledState(sender as RepoTabViewModel);
        }
        else if (e.PropertyName == nameof(RepoTabViewModel.Title)
            && DataContext is MainWindowViewModel titleViewModel)
        {
            UpdateWindowTitle(titleViewModel);
        }
    }

    private void ApplyOverlayEnabledState(RepoTabViewModel? tab)
    {
        var overlayOpen = tab is not null && (tab.IsChangesView || tab.IsFileHistoryView);
        HistoryGrid.IsEnabled = !overlayOpen;
        HistoryDetailsSplitter.IsEnabled = !overlayOpen;
        DetailsBorder.IsEnabled = !overlayOpen;
        ChangesOverlay.IsEnabled = tab is not { IsFileHistoryView: true };
    }

    private void ApplyGraphColumnWidth(RepoTabViewModel? tab)
    {
        if (tab is null || HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        var width = tab.HasCustomGraphWidth || tab.MaxGraphLane < 0
            ? Math.Max(HistoryGraphMinWidth, tab.HistoryColumns.GraphWidth.Value)
            : AutoFitHistoryGraphWidth(tab);
        if (Math.Abs(tab.HistoryColumns.GraphWidth.Value - width) > 0.5)
        {
            tab.HistoryColumns.GraphWidth = new GridLength(width);
        }

        var column = HistoryHeaderGrid.ColumnDefinitions[0];
        if (Math.Abs(column.Width.Value - width) > 0.5)
        {
            column.Width = new GridLength(width);
        }
    }

    private static double AutoFitHistoryGraphWidth(RepoTabViewModel tab) =>
        Math.Clamp(
            CommitGraphControl.RequiredWidthForMaxLane(tab.MaxGraphLane),
            HistoryGraphMinWidth,
            HistoryGraphMaxWidth);

    private void SyncHistorySelectionFromViewModel()
    {
        if (_syncingHistorySelection
            || _historySelectionTab is not { } tab
            || DataContext is not MainWindowViewModel viewModel
            || !ReferenceEquals(viewModel.ActiveTab, tab)
            || tab.IsComparingCommits)
        {
            return;
        }

        _syncingHistorySelection = true;
        try
        {
            var selectedItems = HistoryList.SelectedItems;
            if (selectedItems is null)
            {
                return;
            }

            var row = tab.SelectedCommit;
            if (row is null)
            {
                if (selectedItems.Count > 0)
                {
                    selectedItems.Clear();
                }

                return;
            }

            if (selectedItems.Count == 1 && ReferenceEquals(selectedItems[0], row))
            {
                return;
            }

            selectedItems.Clear();
            if (HistoryList.Items.OfType<HistoryRow>().Contains(row))
            {
                selectedItems.Add(row);
                HistoryList.ScrollIntoView(row);
            }
        }
        finally
        {
            _syncingHistorySelection = false;
        }
    }

    private async void OnWindowOpened(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        await RunUiAsync(async () =>
        {
            viewModel.LogStartup(Program.StartupWatch.ElapsedMilliseconds);
            viewModel.LoadPreferences();
            if (!await EnsureSupportedGitAsync(viewModel))
            {
                _skipSessionSaveOnClose = true;
                Close();
                return;
            }

            ApplyPendingWindowPlacement(viewModel);
            try
            {
                await viewModel.InitializeAsync();
            }
            finally
            {
                if (!_settingsApplied)
                {
                    ApplyLoadedSettings(viewModel);
                }

                _sidebarReady = true;
                TryRestoreSidebarScroll();
                Dispatcher.UIThread.Post(TryRestoreSidebarScroll);
            }
        }, "Startup");
    }

    private async Task<bool> EnsureSupportedGitAsync(MainWindowViewModel viewModel)
    {
        var chosenPathActive = false;
        var pathBeforeChoice = viewModel.GitPath;
        while (true)
        {
            var configuredPath = string.IsNullOrWhiteSpace(viewModel.GitPath) ? null : viewModel.GitPath;
            GitLocation location;
            try
            {
                location = await new GitLocator().LocateAsync(configuredPath);
            }
            catch (Exception exception) when (exception is GitNotFoundException or ArgumentException)
            {
                if (!chosenPathActive)
                {
                    // Keep the existing startup behavior when Git is missing: repository tabs report the failure.
                    return true;
                }

                viewModel.SetStartupGitPath(pathBeforeChoice);
                chosenPathActive = false;
                await new ErrorDialog("Git not found", exception.Message).ShowDialog(this);
                continue;
            }

            if (GitVersionRequirement.IsSupported(location.Version))
            {
                return true;
            }

            var chooseAnother = await new GitTooOldDialog(location.Version, location.ExecutablePath)
                .ShowDialog<bool>(this);
            if (!chooseAnother)
            {
                return false;
            }

            var chosenPath = await PickGitExecutableAsync();
            if (string.IsNullOrWhiteSpace(chosenPath))
            {
                continue;
            }

            pathBeforeChoice = viewModel.GitPath;
            chosenPathActive = true;
            viewModel.SetStartupGitPath(chosenPath);
        }
    }

    private async Task<string?> PickGitExecutableAsync()
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null)
        {
            return null;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select git executable",
            AllowMultiple = false,
        });
        return files.Count == 0 ? null : files[0].Path.LocalPath;
    }

    private void ApplyLoadedSettings(MainWindowViewModel viewModel)
    {
        ApplyTheme(viewModel.Theme);
        ApplyAccent(viewModel.Accent);
        ApplyFontSettings(viewModel);
        ApplyCommandLogRow(viewModel.IsCommandLogVisible);
        ApplyLayout(viewModel.Layout);
        ApplySidebarMode(viewModel.SidebarMode);
        ApplyHistoryColumnWidths(viewModel);
        ApplyGraphColumnWidth(viewModel.ActiveTab);
        ApplyWindowPlacement(viewModel);
        UpdateSidebarLayout();
        _pendingSidebarScrollOffset = Math.Max(0, viewModel.SidebarScrollOffset);
        _restoreSidebarScroll = _pendingSidebarScrollOffset > 0;
        _settingsApplied = true;
    }

    private void TryRestoreSidebarScroll()
    {
        if (!_sidebarReady || !_restoreSidebarScroll || !SidebarBorder.IsVisible)
        {
            return;
        }

        if (SidebarScrollViewer.Extent.Height <= 0 || SidebarScrollViewer.Viewport.Height <= 0)
        {
            return;
        }

        var maxOffset = Math.Max(0, SidebarScrollViewer.Extent.Height - SidebarScrollViewer.Viewport.Height);
        var offset = Math.Min(_pendingSidebarScrollOffset, maxOffset);
        _restoreSidebarScroll = false;
        SidebarScrollViewer.Offset = new Vector(0, offset);
    }

    private void RestoreNormalWindowPlacement()
    {
        var normalPosition = _normalPosition;
        var normalSize = _normalSize;
        Dispatcher.UIThread.Post(() =>
        {
            if (!_placementInitialized || WindowState != WindowState.Normal)
            {
                return;
            }

            var width = Math.Max(MinWidth, normalSize.Width);
            var height = Math.Max(MinHeight, normalSize.Height);
            Position = normalPosition;
            Width = width;
            Height = height;
            _normalPosition = EnsureVisible(normalPosition, width, height);
            _normalSize = new Size(width, height);
            if (_normalPosition != Position)
            {
                Position = _normalPosition;
            }
        });
    }

    private void ApplyWindowPlacement(MainWindowViewModel viewModel)
    {
        var width = viewModel.WindowWidth ?? 1400;
        var height = viewModel.WindowHeight ?? 860;
        Width = Math.Max(MinWidth, width);
        Height = Math.Max(MinHeight, height);
        _normalSize = new Size(Width, Height);
        UpdateResponsiveSidebar();
        if (viewModel.WindowX is int x && viewModel.WindowY is int y)
        {
            _pendingPosition = new PixelPoint(x, y);
            _normalPosition = _pendingPosition.Value;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = _pendingPosition.Value;
        }
        else
        {
            _pendingPosition = null;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
    }

    private void ApplyPendingWindowPlacement(MainWindowViewModel viewModel)
    {
        if (_pendingPosition is { } saved)
        {
            var target = EnsureVisible(saved, Width, Height);
            _normalPosition = target;
            Position = target;
            _pendingPosition = null;
        }
        else if (WindowState == WindowState.Normal)
        {
            _normalPosition = Position;
            _normalSize = ClientSize;
        }

        if (viewModel.WindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }

        if (WindowState == WindowState.Normal)
        {
            _normalPosition = Position;
            _normalSize = ClientSize;
        }

        _placementInitialized = true;
    }

    private PixelPoint EnsureVisible(PixelPoint position, double width, double height)
    {
        var screens = Screens;
        if (screens.All.Count == 0)
        {
            return position;
        }

        var scaling = screens.ScreenFromPoint(position)?.Scaling ?? screens.Primary?.Scaling ?? 1.0;
        var pixelWidth = Math.Max(1, (int)Math.Round(width * scaling));
        var pixelHeight = Math.Max(1, (int)Math.Round(height * scaling));
        var windowRight = position.X + pixelWidth;
        var windowBottom = position.Y + pixelHeight;
        foreach (var screen in screens.All)
        {
            var area = screen.WorkingArea;
            var left = Math.Max(area.X, position.X);
            var top = Math.Max(area.Y, position.Y);
            var right = Math.Min(area.X + area.Width, windowRight);
            var bottom = Math.Min(area.Y + area.Height, windowBottom);
            if (right - left >= 120 && bottom - top >= 80)
            {
                return position;
            }
        }

        var primary = screens.Primary ?? screens.All[0];
        var primaryArea = primary.WorkingArea;
        var primaryWidth = (int)Math.Round(width * primary.Scaling);
        var primaryHeight = (int)Math.Round(height * primary.Scaling);
        var centerX = primaryArea.X + Math.Max(0, (primaryArea.Width - primaryWidth) / 2);
        var centerY = primaryArea.Y + Math.Max(0, (primaryArea.Height - primaryHeight) / 2);
        return new PixelPoint(centerX, centerY);
    }

    private void ApplyHistoryColumnWidths(MainWindowViewModel viewModel)
    {
        if (HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        var columns = HistoryHeaderGrid.ColumnDefinitions;
        columns[0].Width = new GridLength(viewModel.HistoryGraphColumnWidth);
        if (_currentLayout == "Right")
        {
            return;
        }

        columns[4].Width = new GridLength(viewModel.HistoryAuthorColumnWidth);
        columns[6].Width = new GridLength(viewModel.HistoryDateColumnWidth);
        columns[8].Width = new GridLength(viewModel.HistoryCommitColumnWidth);
    }

    private void ApplyHistoryHeaderMode(string layout)
    {
        if (HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        var compact = layout == "Right";
        HistoryDescriptionSplitter.IsVisible = !compact;
        HistoryAuthorHeader.IsVisible = !compact;
        HistoryAuthorSplitter.IsVisible = !compact;
        HistoryDateHeader.IsVisible = !compact;
        HistoryDateSplitter.IsVisible = !compact;
        HistoryCommitHeader.IsVisible = !compact;

        var columns = HistoryHeaderGrid.ColumnDefinitions;
        if (compact)
        {
            for (var index = 3; index < columns.Count; index++)
            {
                columns[index].MinWidth = 0;
                columns[index].Width = new GridLength(0);
            }

            return;
        }

        var viewModel = DataContext as MainWindowViewModel;
        columns[3].MinWidth = 0;
        columns[3].Width = new GridLength(LayoutLimits.SplitterSize);
        columns[4].MinWidth = HistoryAuthorMinWidth;
        columns[4].Width = new GridLength(viewModel?.HistoryAuthorColumnWidth ?? 180);
        columns[5].MinWidth = 0;
        columns[5].Width = new GridLength(LayoutLimits.SplitterSize);
        columns[6].MinWidth = HistoryDateMinWidth;
        columns[6].Width = new GridLength(viewModel?.HistoryDateColumnWidth ?? 140);
        columns[7].MinWidth = 0;
        columns[7].Width = new GridLength(LayoutLimits.SplitterSize);
        columns[8].MinWidth = HistoryCommitMinWidth;
        columns[8].Width = new GridLength(viewModel?.HistoryCommitColumnWidth ?? 80);
    }

    private void ApplyChangesLayout(MainWindowViewModel? viewModel)
    {
        if (viewModel is not null && ChangesGrid.ColumnDefinitions.Count >= 3)
        {
            ChangesGrid.ColumnDefinitions[0].Width = new GridLength(
                Math.Max(LayoutLimits.ChangesListMinWidth, viewModel.ChangesListWidth));
        }
    }

    private void UpdateCommitHeaderMaxHeight()
    {
        if (_currentLayout != "Bottom")
        {
            CommitHeaderBorder.MaxHeight = double.PositiveInfinity;
            return;
        }

        var panelHeight = DetailsBorder.Bounds.Height;
        CommitHeaderBorder.MaxHeight = panelHeight > 0
            ? panelHeight * BottomCommitHeaderMaxHeightRatio
            : double.PositiveInfinity;
    }

    private static void CapturePinnedSidebarWidth(MainWindowViewModel viewModel, Border sidebarBorder)
    {
        if (viewModel.SidebarMode == "Pinned" && sidebarBorder.IsVisible && sidebarBorder.Bounds.Width > 0)
        {
            viewModel.SidebarWidth = Math.Max(LayoutLimits.SidebarMinWidth, sidebarBorder.Bounds.Width);
        }
    }

    private void SaveSessionState()
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var sidebarWidth = viewModel.SidebarWidth;
        if (viewModel.SidebarMode == "Pinned" && SidebarBorder.IsVisible && SidebarBorder.Bounds.Width > 80)
        {
            sidebarWidth = SidebarBorder.Bounds.Width;
        }

        var historyHeight = viewModel.HistoryHeight;
        if (_currentLayout == "Bottom" && MainContentGrid.RowDefinitions.Count >= 3)
        {
            var actualHeight = MainContentGrid.RowDefinitions[2].ActualHeight;
            if (actualHeight > 40)
            {
                historyHeight = actualHeight;
            }
        }

        var filesWidth = viewModel.FilesWidth;
        if (_currentLayout == "Bottom" && DetailsInnerGrid.ColumnDefinitions.Count >= 3 && FilesBorder.Bounds.Width > 80)
        {
            filesWidth = FilesBorder.Bounds.Width;
        }

        var rightDetailsWidth = viewModel.RightDetailsWidth;
        if (_currentLayout == "Right" && MainContentGrid.ColumnDefinitions.Count >= 3)
        {
            var actualWidth = MainContentGrid.ColumnDefinitions[2].ActualWidth;
            if (actualWidth > 80)
            {
                rightDetailsWidth = actualWidth;
            }
        }

        var rightFilesHeight = viewModel.RightFilesHeight;
        if (_currentLayout == "Right" && DetailsInnerGrid.RowDefinitions.Count >= 3)
        {
            var actualHeight = DetailsInnerGrid.RowDefinitions[0].ActualHeight;
            if (actualHeight > 40)
            {
                rightFilesHeight = actualHeight;
            }
        }

        var offFilesWidth = viewModel.OffFilesWidth;
        if (_currentLayout == "Off"
            && DetailsBorder.IsVisible
            && DetailsInnerGrid.ColumnDefinitions.Count >= 3
            && FilesBorder.Bounds.Width > 80)
        {
            offFilesWidth = FilesBorder.Bounds.Width;
        }

        var changesListWidth = viewModel.ChangesListWidth;
        if (ChangesGrid.ColumnDefinitions.Count >= 3 && ChangesGrid.ColumnDefinitions[0].ActualWidth > 150)
        {
            changesListWidth = ChangesGrid.ColumnDefinitions[0].ActualWidth;
        }

        if (HistoryHeaderGrid.ColumnDefinitions.Count >= 9
            && HistoryHeaderGrid.ColumnDefinitions[0].ActualWidth > 0
            && HistoryHeaderGrid.ColumnDefinitions[4].ActualWidth > 0
            && HistoryHeaderGrid.ColumnDefinitions[6].ActualWidth > 0
            && HistoryHeaderGrid.ColumnDefinitions[8].ActualWidth > 0)
        {
            var columns = HistoryHeaderGrid.ColumnDefinitions;
            viewModel.UpdateHistoryColumnWidths(new HistoryColumnWidths
            {
                GraphWidth = new GridLength(Math.Max(60, columns[0].ActualWidth)),
                AuthorWidth = new GridLength(Math.Max(40, columns[4].ActualWidth)),
                DateWidth = new GridLength(Math.Max(40, columns[6].ActualWidth)),
                CommitWidth = new GridLength(Math.Max(40, columns[8].ActualWidth)),
            });
        }

        if (SidebarBorder.IsVisible && SidebarBorder.Bounds.Height > 0)
        {
            viewModel.SidebarScrollOffset = Math.Max(0, SidebarScrollViewer.Offset.Y);
        }

        var maximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            _normalPosition = Position;
            _normalSize = ClientSize;
        }

        var normalWidth = _normalSize.Width > 200 ? _normalSize.Width : Width;
        var normalHeight = _normalSize.Height > 150 ? _normalSize.Height : Height;
        viewModel.SaveWindowPlacement(_normalPosition.X, _normalPosition.Y, normalWidth, normalHeight, maximized);
        viewModel.SaveLayoutSizes(sidebarWidth, historyHeight, filesWidth, rightDetailsWidth, rightFilesHeight, offFilesWidth, changesListWidth);
    }

    private void OnCycleThemeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var next = viewModel.Theme switch
        {
            "System" => "Light",
            "Light" => "Dark",
            _ => "System",
        };
        SwitchTheme(viewModel, next);
    }

    private void OnMenuThemeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string theme } && DataContext is MainWindowViewModel viewModel)
        {
            SwitchTheme(viewModel, theme);
        }
    }

    private void SwitchTheme(MainWindowViewModel viewModel, string theme)
    {
        viewModel.SetTheme(theme);
        ApplyTheme(viewModel.Theme);
    }

    private static void ApplyTheme(string theme)
    {
        if (Application.Current is App app)
        {
            app.SetTheme(theme switch
            {
                "Light" => ThemeVariant.Light,
                "Dark" => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            });
        }
    }

    private static void ApplyAccent(string accent)
    {
        if (Application.Current is App app)
        {
            app.SetAccentOverride(accent);
        }
    }

    private void ApplyFontSettings(MainWindowViewModel viewModel)
    {
        var font = viewModel.UiFontSelection;
        FontFamily = string.IsNullOrWhiteSpace(font.Family)
            ? FontFamily.Default
            : new FontFamily(font.Family);
        FontStyle = FontStyle.Normal;
        FontWeight = font.Weight;
        FontStretch = FontStretch.Normal;
        var scale = Math.Clamp(font.Size, 8, 32) / 12.0;
        FontSize = 14.0 * scale;
        if (Application.Current is { } app)
        {
            app.Resources["UiFontFamily"] = FontFamily;
            app.Resources["UiFontWeight"] = font.Weight;
            foreach (var size in new[] { 9, 10, 11, 12, 13, 14, 15, 16, 24 })
            {
                app.Resources[$"UiFont{size}"] = Math.Round(size * scale, 2);
            }

            app.Resources["HistoryRowHeight"] = Math.Round(HistoryRowBaseHeight * scale, 2);
            app.Resources["HistoryRowCompactHeight"] = Math.Round(HistoryRowCompactBaseHeight * scale, 2);
            if (app is App woodpileApp)
            {
                woodpileApp.NotifyFontSettingsChanged();
            }
        }
    }

    private void ApplyCommandLogRow(bool visible)
    {
        if (RootGrid.RowDefinitions.Count < 7)
        {
            return;
        }

        var row = RootGrid.RowDefinitions[5];
        var windowHeight = Bounds.Height > 0
            ? Bounds.Height
            : (DataContext as MainWindowViewModel)?.WindowHeight ?? 800;
        var maxHeight = Math.Max(120, windowHeight * 0.4);
        if (visible)
        {
            row.MinHeight = 0;
            row.MaxHeight = maxHeight;
            row.Height = new GridLength(Math.Min(Math.Max(120, _commandLogHeight), maxHeight));
        }
        else
        {
            if (row.ActualHeight > 0)
            {
                _commandLogHeight = Math.Min(row.ActualHeight, maxHeight);
            }

            row.MinHeight = 0;
            row.MaxHeight = double.PositiveInfinity;
            row.Height = new GridLength(0);
        }
    }

    private void OnToggleCommandLogClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.ToggleCommandLog();
        }
    }

    private void OnCloseCommandLogClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.CloseCommandLog();
        }
    }

    private async void OnCopyCommandClick(object? sender, RoutedEventArgs e) =>
        await RunUiAsync(() => CopyCommandLogAsync(rows: false), "Copy command");

    private async Task CopyTextAsync(string text)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        try
        {
            await clipboard.SetTextAsync(text);
        }
        catch (Exception exception)
        {
            if (DataContext is MainWindowViewModel viewModel)
            {
                viewModel.StatusMessage = $"Failed to copy to clipboard: {exception.Message}";
            }
        }
    }

    private async void OnOptimizeRepositoryClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            var error = await ExecuteCommandAsync(
                tab,
                "Optimizing repository",
                (output, token) => tab.OptimizeRepositoryAsync(output, token));
            if (error is not null)
            {
                return;
            }

            if (!string.IsNullOrEmpty(tab.LastHealthReport))
            {
                viewModel.StatusMessage = tab.LastHealthReport;
            }

            if (tab.LastOptimizationRevertedFsmonitor)
            {
                tab.HealthSuggestionDismissed = true;
                viewModel.DismissRepositoryHealthSuggestion(tab.RepoPath);
            }
        }, "Optimize repository");
    }

    private void OnDismissHealthSuggestionClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        tab.DismissHealthSuggestion();
        viewModel.DismissRepositoryHealthSuggestion(tab.RepoPath);
    }

    private void OnCloseHealthBannerClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.CloseHealthBanner();
        }
    }

    private async void OnSettingsClick(object? sender, RoutedEventArgs e) =>
        await ShowSettingsDialogAsync();

    private async void OnStatusRepositorySettingsClick(object? sender, RoutedEventArgs e) =>
        await ShowSettingsDialogAsync("Repository");

    private async Task ShowSettingsDialogAsync(string? initialTab = null)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel)
            {
                return;
            }

            var repoPath = viewModel.ActiveTab?.RepoPath;
            if (!string.IsNullOrWhiteSpace(initialTab))
            {
                _settingsPage = initialTab;
            }

            var dialog = new SettingsDialog(
                viewModel.CreateSettingsDialogResult(repoPath),
                repoPath,
                _platformShell,
                result =>
                {
                    _settingsPage = result.Page;
                    viewModel.ApplySettingsDialogResult(result, repoPath);
                    ApplyLiveSettings(viewModel);
                },
                _settingsPage);
            await dialog.ShowDialog(this);
        }, "Settings");
    }

    private void ApplyLiveSettings(MainWindowViewModel viewModel)
    {
        ApplyTheme(viewModel.Theme);
        ApplyAccent(viewModel.Accent);
        ApplyFontSettings(viewModel);
        if (!string.Equals(_currentLayout, viewModel.Layout, StringComparison.Ordinal))
        {
            ApplyLayout(viewModel.Layout);
        }

        if (!string.Equals(_currentSidebarMode, ResolveSidebarMode(viewModel.SidebarMode), StringComparison.Ordinal))
        {
            ApplySidebarMode(viewModel.SidebarMode);
        }

        foreach (var tab in viewModel.Tabs)
        {
            tab.WorktreeActiveThresholdMinutes = viewModel.WorktreeActiveThresholdMinutes;
            tab.SetAutoFetchMinutes(viewModel.AutoFetchMinutes);
            var baseBranch = viewModel.GetRepositoryBaseBranch(tab.RepoPath);
            if (!string.Equals(tab.BaseBranch, baseBranch, StringComparison.Ordinal))
            {
                tab.BaseBranch = baseBranch;
                App.FireAndForget(tab.LoadHistoryAsync(), "Load history");
            }

            var ignoreDirtySubmodules = viewModel.GetRepositorySettings(tab.RepoPath).IgnoreDirtySubmodules;
            if (tab.IgnoreDirtySubmodules != ignoreDirtySubmodules)
            {
                tab.IgnoreDirtySubmodules = ignoreDirtySubmodules;
                App.FireAndForget(RefreshTabInfoSafeAsync(tab), "Refresh tab info");
            }
        }

        viewModel.ApplyRepositoryDisplayNames();
    }

    private static async Task RefreshTabInfoSafeAsync(RepoTabViewModel tab)
    {
        try
        {
            await tab.RefreshInfoAsync();
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            (Application.Current as App)?.LogCritical("Refresh tab info", exception);
        }
    }

    private void OnSidebarModeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var next = viewModel.SidebarMode switch
        {
            "Pinned" => "Collapsed",
            "Collapsed" => "AutoHide",
            _ => "Pinned",
        };
        SwitchSidebarMode(viewModel, next);
    }

    private void OnMenuSidebarClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string mode } && DataContext is MainWindowViewModel viewModel)
        {
            SwitchSidebarMode(viewModel, mode);
        }
    }

    private void SwitchSidebarMode(MainWindowViewModel viewModel, string mode)
    {
        CapturePinnedSidebarWidth(viewModel, SidebarBorder);
        viewModel.SetSidebarMode(mode);
        ApplySidebarMode(viewModel.SidebarMode);
    }

    private void OnSidebarPinClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var next = viewModel.SidebarMode == "Pinned" ? "AutoHide" : "Pinned";
        SwitchSidebarMode(viewModel, next);
    }

    private void OnSidebarSectionClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel || sender is not Button { Tag: string section })
        {
            return;
        }

        switch (section)
        {
            case "WorkingCopy":
                viewModel.SidebarWorkingCopyExpanded = !viewModel.SidebarWorkingCopyExpanded;
                break;
            case "Branches":
                viewModel.SidebarBranchesExpanded = !viewModel.SidebarBranchesExpanded;
                break;
            case "Worktrees":
                viewModel.SidebarWorktreesExpanded = !viewModel.SidebarWorktreesExpanded;
                break;
            case "Remotes":
                viewModel.SidebarRemotesExpanded = !viewModel.SidebarRemotesExpanded;
                break;
            case "Tags":
                viewModel.SidebarTagsExpanded = !viewModel.SidebarTagsExpanded;
                break;
            case "Stash":
                viewModel.SidebarStashExpanded = !viewModel.SidebarStashExpanded;
                break;
            case "Submodules":
                viewModel.SidebarSubmodulesExpanded = !viewModel.SidebarSubmodulesExpanded;
                break;
        }

        UpdateSidebarLayout();
    }

    private void UpdateSidebarLayout()
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var sidebarHeight = SidebarScrollViewer.Bounds.Height;
        if (sidebarHeight > 0)
        {
            var maxHeight = sidebarHeight * SidebarWorktreesMaxHeightRatio;
            if (Math.Abs(SidebarWorktreesScroll.MaxHeight - maxHeight) > 0.01)
            {
                SidebarWorktreesScroll.MaxHeight = maxHeight;
            }
        }

        var hasRefList = viewModel.SidebarRemotesExpanded || viewModel.SidebarTagsExpanded;
        var hasExpandedList = viewModel.SidebarBranchesExpanded || hasRefList;
        if (!hasExpandedList)
        {
            if (SidebarScrollViewer.VerticalScrollBarVisibility != ScrollBarVisibility.Auto)
            {
                SidebarScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            }

            SetSidebarListRowExpanded(LocalBranchesList, false, 0);
            SetSidebarListRowExpanded(RemoteBranchesList, false, 0);
            SetSidebarListRowExpanded(TagsList, false, 0);
            return;
        }

        // Each expanded list row is Auto with MaxHeight: short lists keep their content height and only
        // the lists that need more room share the remaining sidebar height.
        var listStates = new (Control List, bool Expanded, int RowCount, double Weight)[]
        {
            (LocalBranchesList, viewModel.SidebarBranchesExpanded, LocalBranchesList.ItemCount, hasRefList ? 0.25 : 1),
            (RemoteBranchesList, viewModel.SidebarRemotesExpanded, RemoteBranchesList.ItemCount, 1),
            (TagsList, viewModel.SidebarTagsExpanded, TagsList.ItemCount, 1),
        };
        var listRowIndices = new int[listStates.Length];
        for (var index = 0; index < listStates.Length; index++)
        {
            listRowIndices[index] = Grid.GetRow(listStates[index].List);
        }

        if (sidebarHeight <= 0)
        {
            // Not measured yet: show up to eight rows per expanded list until the first layout pass gives a height.
            for (var index = 0; index < listStates.Length; index++)
            {
                var state = listStates[index];
                SetSidebarListRowExpanded(
                    state.List,
                    state.Expanded,
                    state.Expanded ? Math.Min(state.RowCount, SidebarListFullRows) * SidebarListRowHeight : 0);
            }

            if (SidebarScrollViewer.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled)
            {
                SidebarScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            }

            return;
        }

        var available = Math.Max(0, sidebarHeight - GetSidebarNonListHeight(listRowIndices));
        var shortHeight = 0.0;
        var minLongHeight = 0.0;
        for (var index = 0; index < listStates.Length; index++)
        {
            var state = listStates[index];
            if (!state.Expanded)
            {
                continue;
            }

            var natural = state.RowCount * SidebarListRowHeight;
            if (state.RowCount <= SidebarListFullRows)
            {
                shortHeight += natural;
            }
            else
            {
                minLongHeight += Math.Min(state.RowCount, SidebarListMinRows) * SidebarListRowHeight;
            }
        }

        var useOuterScroll = shortHeight + minLongHeight > available + 0.01;
        var scrollVisibility = useOuterScroll ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (SidebarScrollViewer.VerticalScrollBarVisibility != scrollVisibility)
        {
            SidebarScrollViewer.VerticalScrollBarVisibility = scrollVisibility;
        }

        var maxHeights = new double[listStates.Length];
        if (useOuterScroll)
        {
            for (var index = 0; index < listStates.Length; index++)
            {
                var state = listStates[index];
                if (state.Expanded)
                {
                    maxHeights[index] = Math.Min(state.RowCount, SidebarListFullRows) * SidebarListRowHeight;
                }
            }
        }
        else
        {
            var remaining = available;
            var longLists = new List<int>();
            for (var index = 0; index < listStates.Length; index++)
            {
                var state = listStates[index];
                if (!state.Expanded)
                {
                    continue;
                }

                if (state.RowCount <= SidebarListFullRows)
                {
                    maxHeights[index] = state.RowCount * SidebarListRowHeight;
                    remaining = Math.Max(0, remaining - maxHeights[index]);
                }
                else
                {
                    longLists.Add(index);
                }
            }

            while (longLists.Count > 0)
            {
                var totalWeight = longLists.Sum(index => listStates[index].Weight);
                var capped = false;
                for (var longIndex = 0; longIndex < longLists.Count; longIndex++)
                {
                    var index = longLists[longIndex];
                    var natural = listStates[index].RowCount * SidebarListRowHeight;
                    var share = totalWeight > 0 ? remaining * listStates[index].Weight / totalWeight : 0;
                    if (natural <= share + 0.01)
                    {
                        maxHeights[index] = natural;
                        remaining = Math.Max(0, remaining - natural);
                        longLists.RemoveAt(longIndex);
                        capped = true;
                        break;
                    }
                }

                if (capped)
                {
                    continue;
                }

                foreach (var index in longLists)
                {
                    maxHeights[index] = totalWeight > 0
                        ? remaining * listStates[index].Weight / totalWeight
                        : 0;
                }

                break;
            }
        }

        for (var index = 0; index < listStates.Length; index++)
        {
            var state = listStates[index];
            SetSidebarListRowExpanded(state.List, state.Expanded, maxHeights[index]);
        }

        if (!useOuterScroll && SidebarScrollViewer.Offset.Y != 0)
        {
            SidebarScrollViewer.Offset = new Vector(0, 0);
        }
    }

    private double GetSidebarNonListHeight(int[] listRows)
    {
        var rows = SidebarContentGrid.RowDefinitions;
        var total = SidebarContentGrid.Margin.Top + SidebarContentGrid.Margin.Bottom;
        total += SidebarContentGrid.RowSpacing * Math.Max(0, rows.Count - 1);
        for (var index = 0; index < rows.Count; index++)
        {
            if (Array.IndexOf(listRows, index) < 0)
            {
                total += rows[index].ActualHeight;
            }
        }

        return total;
    }

    private void SetSidebarListRowExpanded(Control list, bool expanded, double maxHeight)
    {
        var row = Grid.GetRow(list);
        if (row < 0 || row >= SidebarContentGrid.RowDefinitions.Count)
        {
            return;
        }

        var definition = SidebarContentGrid.RowDefinitions[row];
        if (!definition.Height.Equals(GridLength.Auto))
        {
            definition.Height = GridLength.Auto;
        }

        if (definition.MinHeight != 0)
        {
            definition.MinHeight = 0;
        }

        var targetMaxHeight = expanded ? Math.Max(0, maxHeight) : double.PositiveInfinity;
        if (double.IsPositiveInfinity(definition.MaxHeight) && double.IsPositiveInfinity(targetMaxHeight))
        {
            return;
        }

        if (Math.Abs(definition.MaxHeight - targetMaxHeight) > 0.01)
        {
            definition.MaxHeight = targetMaxHeight;
        }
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
        if (DataContext is MainWindowViewModel viewModel && viewModel.SidebarMode == "AutoHide")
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
        if (!string.Equals(_currentSidebarMode, mode, StringComparison.Ordinal))
        {
            ApplySidebarMode(viewModel.SidebarMode);
        }
    }

    private string ResolveSidebarMode(string mode)
    {
        if (mode != "Pinned")
        {
            return mode;
        }

        var width = ClientSize.Width > 0 ? ClientSize.Width : Width;
        var required = LayoutLimits.SidebarMinWidth + LayoutLimits.SplitterSize + GetMainContentMinWidth();
        return width > 0 && (width <= AutoCollapseSidebarWidth || width < required)
            ? "Collapsed"
            : mode;
    }

    private void ApplySidebarMode(string mode)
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

        if (mode == "Pinned")
        {
            _sidebarOverlayOpen = false;
            var sidebarWidth = Math.Max(
                LayoutLimits.SidebarMinWidth,
                (DataContext as MainWindowViewModel)?.SidebarWidth ?? 260);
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

        if (mode == "Collapsed")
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
        SidebarRevealButton.IsVisible = mode == "Collapsed";
        Grid.SetColumn(SidebarRevealButton, 0);
        SidebarHoverEdge.IsVisible = mode == "AutoHide";

        if (_sidebarOverlayOpen)
        {
            var sidebarWidth = Math.Max(
                LayoutLimits.SidebarMinWidth,
                (DataContext as MainWindowViewModel)?.SidebarWidth ?? 260);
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

    private async void OnSearchViaGitClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await tab.SearchFilesViaGitAsync();
            }
        }, "Search files");
    }

    private void OnSidebarFilterKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && sender is TextBox box)
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                tab.SidebarFilter = string.Empty;
            }

            box.Text = string.Empty;
            e.Handled = true;
        }
    }

    private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && sender is TextBox box)
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                tab.SearchText = string.Empty;
            }

            box.Text = string.Empty;
            e.Handled = true;
        }
    }

    private void OnHistoryGraphSplitterDragDelta(object? sender, VectorEventArgs e)
    {
        _historyGraphDragMoved = true;
    }

    private void OnHistoryGraphSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        if (!_historyGraphDragMoved)
        {
            return;
        }

        _historyGraphDragMoved = false;
        if (DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        var column = HistoryHeaderGrid.ColumnDefinitions[0];
        var width = Math.Max(
            HistoryGraphMinWidth,
            column.Width.GridUnitType == GridUnitType.Pixel ? column.Width.Value : column.ActualWidth);
        tab.HasCustomGraphWidth = true;
        tab.HistoryColumns.GraphWidth = new GridLength(width);
        viewModel.SaveRepositoryHistoryGraphWidth(tab.RepoPath, width);
    }

    private void OnHistoryGraphSplitterDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        _historyGraphDragMoved = false;
        tab.HasCustomGraphWidth = false;
        viewModel.ClearRepositoryHistoryGraphWidth(tab.RepoPath);
        ApplyGraphColumnWidth(tab);
        e.Handled = true;
    }

    private void OnHistoryDescriptionSplitterDoubleTapped(object? sender, TappedEventArgs e) =>
        AutoFitHistoryDetailColumns(e, author: true);

    private void OnHistoryAuthorSplitterDoubleTapped(object? sender, TappedEventArgs e) =>
        AutoFitHistoryDetailColumns(e, author: true, date: true);

    private void OnHistoryDateSplitterDoubleTapped(object? sender, TappedEventArgs e) =>
        AutoFitHistoryDetailColumns(e, date: true, commit: true);

    private void AutoFitHistoryDetailColumns(TappedEventArgs e, bool author = false, bool date = false, bool commit = false)
    {
        if (_currentLayout == "Right"
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        var fontSize = HistoryAuthorHeader.FontSize > 0 ? HistoryAuthorHeader.FontSize : 12;
        var columns = HistoryHeaderGrid.ColumnDefinitions;
        if (author)
        {
            var width = Math.Max(HistoryAuthorMinWidth, MeasureHistoryAuthorWidth(tab, fontSize));
            tab.HistoryColumns.AuthorWidth = new GridLength(width);
            columns[4].Width = new GridLength(width);
        }

        if (date)
        {
            var width = Math.Max(HistoryDateMinWidth, MeasureHistoryDateWidth(fontSize));
            tab.HistoryColumns.DateWidth = new GridLength(width);
            columns[6].Width = new GridLength(width);
        }

        if (commit)
        {
            var width = Math.Max(HistoryCommitMinWidth, MeasureHistoryCommitWidth(fontSize));
            tab.HistoryColumns.CommitWidth = new GridLength(width);
            columns[8].Width = new GridLength(width);
        }

        viewModel.UpdateHistoryColumnWidths(tab.HistoryColumns);
        viewModel.PersistPreferences();
        e.Handled = true;
    }

    private void OnHistoryHeaderLayoutUpdated(object? sender, EventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || HistoryHeaderGrid.ColumnDefinitions.Count < 9)
        {
            return;
        }

        var columns = HistoryHeaderGrid.ColumnDefinitions;
        var widths = tab.HistoryColumns;
        var graphWidth = columns[0].ActualWidth;
        if (double.IsNaN(graphWidth) || graphWidth <= 0)
        {
            return;
        }

        if (_currentLayout == "Right")
        {
            var targetGraphWidth = graphWidth;
            if (HistoryHeaderGrid.Bounds.Width > 9)
            {
                var maxGraphWidth = HistoryHeaderGrid.Bounds.Width
                    - LayoutLimits.SplitterSize
                    - HistoryDescriptionMinWidth;
                targetGraphWidth = Math.Min(graphWidth, Math.Max(HistoryGraphMinWidth, maxGraphWidth));
            }

            ApplyHistoryColumnWidth(columns[0], targetGraphWidth, widths.GraphWidth, value => widths.GraphWidth = value, HistoryGraphMinWidth);
            return;
        }

        var actual = new[]
        {
            graphWidth,
            columns[4].ActualWidth,
            columns[6].ActualWidth,
            columns[8].ActualWidth,
        };
        if (actual.Any(width => double.IsNaN(width) || width <= 0))
        {
            return;
        }

        var fixedWidths = actual;
        if (HistoryHeaderGrid.Bounds.Width > 9)
        {
            var splittersWidth = 0.0;
            foreach (var index in new[] { 1, 3, 5, 7 })
            {
                var splitter = columns[index].ActualWidth;
                splittersWidth += splitter > 0 ? splitter : LayoutLimits.SplitterSize;
            }

            fixedWidths = FitHistoryColumnWidths(
                HistoryHeaderGrid.Bounds.Width - splittersWidth - HistoryDescriptionMinWidth,
                actual);
        }

        ApplyHistoryColumnWidth(columns[0], fixedWidths[0], widths.GraphWidth, value => widths.GraphWidth = value, HistoryGraphMinWidth);
        ApplyHistoryColumnWidth(columns[4], fixedWidths[1], widths.AuthorWidth, value => widths.AuthorWidth = value, HistoryAuthorMinWidth);
        ApplyHistoryColumnWidth(columns[6], fixedWidths[2], widths.DateWidth, value => widths.DateWidth = value, HistoryDateMinWidth);
        ApplyHistoryColumnWidth(columns[8], fixedWidths[3], widths.CommitWidth, value => widths.CommitWidth = value, HistoryCommitMinWidth);
        viewModel.UpdateHistoryColumnWidths(widths);
    }

    private static void ApplyHistoryColumnWidth(
        ColumnDefinition column,
        double targetWidth,
        GridLength current,
        Action<GridLength> setter,
        double minimum)
    {
        var value = Math.Max(minimum, targetWidth);
        if (Math.Abs(column.Width.Value - value) > 0.5)
        {
            column.Width = new GridLength(value);
        }

        if (Math.Abs(current.Value - value) > 0.5)
        {
            setter(new GridLength(value));
        }
    }

    private double MeasureHistoryAuthorWidth(RepoTabViewModel tab, double fontSize)
    {
        var longest = string.Empty;
        if (tab.HistoryItems is HistoryItemsSource source)
        {
            var index = source.Index;
            for (var i = 0; i < source.Count; i++)
            {
                var author = index.GetAuthor(i);
                if (author.Length > longest.Length)
                {
                    longest = author;
                }
            }
        }
        else if (tab.HistoryItems is { } items)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i] is HistoryRow row && row.Author.Length > longest.Length)
                {
                    longest = row.Author;
                }
            }
        }

        var headerTypeface = new Typeface(
            HistoryAuthorHeader.FontFamily,
            HistoryAuthorHeader.FontStyle,
            HistoryAuthorHeader.FontWeight);
        var rowTypeface = new Typeface(FontFamily, FontStyle.Normal, FontWeight);
        return Math.Max(
            MeasureHistoryText(HistoryAuthorHeader.Text ?? "Author", headerTypeface, fontSize) + HistoryCellHorizontalPadding,
            MeasureHistoryText(longest, rowTypeface, fontSize) + HistoryCellHorizontalPadding);
    }

    private double MeasureHistoryDateWidth(double fontSize)
    {
        var headerTypeface = new Typeface(
            HistoryDateHeader.FontFamily,
            HistoryDateHeader.FontStyle,
            HistoryDateHeader.FontWeight);
        var rowTypeface = new Typeface(FontFamily, FontStyle.Normal, FontWeight);
        var width = MeasureHistoryText(HistoryDateHeader.Text ?? "Date", headerTypeface, fontSize)
            + HistoryCellHorizontalPadding;
        foreach (var sample in new[] { "just now", "59 min ago", "23 h ago", "yesterday", "6 days ago", "2024-12-31" })
        {
            width = Math.Max(
                width,
                MeasureHistoryText(sample, rowTypeface, fontSize) + HistoryCellHorizontalPadding);
        }

        return width;
    }

    private double MeasureHistoryCommitWidth(double fontSize)
    {
        var headerTypeface = new Typeface(
            HistoryCommitHeader.FontFamily,
            HistoryCommitHeader.FontStyle,
            HistoryCommitHeader.FontWeight);
        var rowTypeface = new Typeface(
            new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono"),
            FontStyle.Normal,
            FontWeight.Normal);
        return Math.Max(
            MeasureHistoryText(HistoryCommitHeader.Text ?? "Commit", headerTypeface, fontSize) + HistoryCellHorizontalPadding,
            MeasureHistoryText("0000000", rowTypeface, fontSize) + HistoryCellHorizontalPadding);
    }

    private static double MeasureHistoryText(string text, Typeface typeface, double fontSize) =>
        string.IsNullOrEmpty(text)
            ? 0
            : new FormattedText(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                fontSize,
                Brushes.Black).Width;

    private static double[] FitHistoryColumnWidths(double available, double[] current)
    {
        var minimums = new[]
        {
            HistoryGraphMinWidth,
            HistoryAuthorMinWidth,
            HistoryDateMinWidth,
            HistoryCommitMinWidth,
        };
        var total = 0.0;
        var minimumTotal = 0.0;
        for (var i = 0; i < current.Length; i++)
        {
            total += current[i];
            minimumTotal += minimums[i];
        }

        if (available <= 0 || total <= available)
        {
            return current;
        }

        if (available <= minimumTotal)
        {
            return minimums;
        }

        var result = new double[current.Length];
        var otherMinimumTotal = minimumTotal - minimums[0];
        var maxGraphWidth = Math.Max(minimums[0], available - otherMinimumTotal);
        result[0] = Math.Clamp(current[0], minimums[0], maxGraphWidth);

        var otherAvailable = Math.Max(otherMinimumTotal, available - result[0]);
        var otherTotal = 0.0;
        for (var i = 1; i < current.Length; i++)
        {
            otherTotal += current[i];
        }

        if (otherTotal <= otherAvailable)
        {
            return result;
        }

        var scale = otherAvailable / otherTotal;
        var scaledTotal = 0.0;
        for (var i = 1; i < current.Length; i++)
        {
            result[i] = Math.Max(minimums[i], current[i] * scale);
            scaledTotal += result[i];
        }

        if (scaledTotal > otherAvailable)
        {
            var headroom = scaledTotal - otherMinimumTotal;
            var excess = scaledTotal - otherAvailable;
            var factor = headroom > 0 ? Math.Max(0, 1 - (excess / headroom)) : 0;
            for (var i = 1; i < result.Length; i++)
            {
                result[i] = minimums[i] + (result[i] - minimums[i]) * factor;
            }
        }

        return result;
    }


    private void OnSetLayoutClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string layout } && DataContext is MainWindowViewModel viewModel)
        {
            SwitchLayout(viewModel, layout);
        }
    }

    private void OnMenuLayoutClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string layout } && DataContext is MainWindowViewModel viewModel)
        {
            SwitchLayout(viewModel, layout);
        }
    }

    private void OnExitClick(object? sender, RoutedEventArgs e) => Close();

    private async void OnOpenLogFolderClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            var logsDirectory = AppPaths.ForCurrentProcess().LogsDirectory;
            await RunShellActionAsync("Open log folder", () =>
            {
                Directory.CreateDirectory(logsDirectory);
                _platformShell.OpenFolder(logsDirectory);
            });
        }, "Open log folder");
    }

    private async void OnOpenTerminalClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            await RunShellActionAsync("Open terminal", () => _platformShell.OpenTerminal(tab.RepoPath, viewModel.TerminalCommand));
        }, "Open terminal");
    }

    private async void OnOpenExplorerClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            await RunShellActionAsync(PlatformText.OpenInFolder, () => _platformShell.OpenFolder(tab.RepoPath));
        }, PlatformText.OpenInFolder);
    }

    private void OnWindowTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        // Tab navigation runs before the bubbling KeyDown handler, so tab switching must be intercepted here.
        if (e.Key != Key.Tab
            || e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            || !e.KeyModifiers.HasFlag(PlatformModifier)
            || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        e.Handled = true;
        SwitchTab(viewModel, e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
    }

    private async void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel)
            {
                return;
            }

            var modifier = PlatformModifier;
            if (viewModel.ActiveTab is { Progress.IsVisible: true } progressTab)
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    if (progressTab.Progress.IsRunning)
                    {
                        progressTab.Progress.Cancel();
                    }
                    else
                    {
                        progressTab.Progress.Dismiss();
                    }

                    return;
                }

                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    if (!progressTab.Progress.IsRunning)
                    {
                        progressTab.Progress.Dismiss();
                    }

                    return;
                }

                if (e.KeyModifiers != modifier || (e.Key != Key.T && e.Key != Key.W))
                {
                    return;
                }
            }

            if (e.KeyModifiers.HasFlag(modifier))
            {
                var hasShift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                var hasAlt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
                if (e.Key == Key.T && !hasShift && !hasAlt)
                {
                    e.Handled = true;
                    await OpenRepositoryPickerAsync();
                    return;
                }

                if (e.Key == Key.W && !hasShift && !hasAlt)
                {
                    e.Handled = true;
                    CloseActiveTab(viewModel);
                    return;
                }

                if (e.Key == Key.F && !hasShift && !hasAlt)
                {
                    if (viewModel.ActiveTab is { } searchTab)
                    {
                        searchTab.IsChangesView = false;
                        searchTab.CloseFileHistory();
                    }

                    SearchBox.Focus();
                    SearchBox.SelectAll();
                    e.Handled = true;
                    return;
                }

                if (e.Key == Key.B && hasShift && !hasAlt)
                {
                    ShowBranchPicker(BranchButton);
                    e.Handled = true;
                    return;
                }

                if (e.Key == Key.B && !hasShift && !hasAlt)
                {
                    var next = viewModel.SidebarMode == "Pinned" ? "AutoHide" : "Pinned";
                    SwitchSidebarMode(viewModel, next);
                    e.Handled = true;
                    return;
                }

                if ((e.Key is Key.D1 or Key.NumPad1) && !hasShift && !hasAlt)
                {
                    SwitchLayout(viewModel, "Bottom");
                    e.Handled = true;
                    return;
                }

                if ((e.Key is Key.D2 or Key.NumPad2) && !hasShift && !hasAlt)
                {
                    SwitchLayout(viewModel, "Right");
                    e.Handled = true;
                    return;
                }

                if ((e.Key is Key.D3 or Key.NumPad3) && !hasShift && !hasAlt)
                {
                    SwitchLayout(viewModel, "Off");
                    e.Handled = true;
                    return;
                }
            }

            if (e.Key == Key.F5 && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                await RefreshActiveTabAsync(viewModel);
                return;
            }

            if (e.Key == Key.Escape && viewModel.ActiveTab is { IsFileHistoryView: true } fileHistoryTab)
            {
                fileHistoryTab.CloseFileHistory();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape && _sidebarOverlayOpen)
            {
                _sidebarOverlayOpen = false;
                ApplySidebarMode(viewModel.SidebarMode);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape && _currentLayout == "Off" && _offDetailsOpen)
            {
                _offDetailsOpen = false;
                ApplyLayout(_currentLayout);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && _currentLayout == "Off" && viewModel.ActiveTab?.SelectedCommit is not null)
            {
                _offDetailsOpen = true;
                ApplyLayout(_currentLayout);
                e.Handled = true;
            }
        }, "Keyboard shortcut");
    }

    private async void OnHistorySelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (_syncingHistorySelection
                || sender is not ListBox list
                || DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            var selected = new List<HistoryRow>();
            if (list.SelectedItems is not null)
            {
                foreach (var item in list.Items)
                {
                    if (item is HistoryRow row && list.SelectedItems.Contains(row))
                    {
                        selected.Add(row);
                    }
                }
            }

            if (selected.Count == 2)
            {
                await tab.ShowCommitComparisonAsync(selected[1], selected[0]);
                return;
            }

            HistoryRow? target = selected.Count switch
            {
                0 => null,
                1 => selected[0],
                _ => tab.SelectedCommit is { } current && selected.Contains(current) ? current : selected[0],
            };
            await tab.ShowSingleCommitAsync(target);
        }, "Commit details");
    }

    private void OnHistoryListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_currentLayout == "Off"
            && DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab?.SelectedCommit is not null)
        {
            _offDetailsOpen = true;
            ApplyLayout(_currentLayout);
        }
    }

    private static KeyModifiers PlatformModifier => Shortcuts.PlatformModifier;

    private void SwitchLayout(MainWindowViewModel viewModel, string layout)
    {
        viewModel.SetLayout(layout);
        ApplyLayout(viewModel.Layout);
    }

    private void ApplyLayout(string layout)
    {
        if (_layoutApplied)
        {
            SaveSessionState();
        }

        _currentLayout = layout;
        ApplyHistoryHeaderMode(layout);
        HistoryList.ItemTemplate = (IDataTemplate?)Resources[
            layout == "Right" ? "HistoryRowCompactTemplate" : "HistoryRowSingleTemplate"];

        var sizes = DataContext as MainWindowViewModel;

        if (layout == "Bottom")
        {
            _offDetailsOpen = false;
            MainContentGrid.RowDefinitions = new RowDefinitions
            {
                new RowDefinition
                {
                    Height = new GridLength(1, GridUnitType.Star),
                    MinHeight = LayoutLimits.HistoryMinHeight,
                },
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition
                {
                    Height = new GridLength(Math.Max(LayoutLimits.DetailsMinHeight, sizes?.HistoryHeight ?? 220)),
                    MinHeight = LayoutLimits.DetailsMinHeight,
                },
            };
            MainContentGrid.ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                    MinWidth = LayoutLimits.HistoryMinWidth,
                },
            };
            Grid.SetRow(HistoryGrid, 0);
            Grid.SetColumn(HistoryGrid, 0);
            HistoryDetailsSplitter.IsVisible = true;
            Grid.SetRow(HistoryDetailsSplitter, 1);
            Grid.SetColumn(HistoryDetailsSplitter, 0);
            ConfigureMainSplitter(columns: false);
            Grid.SetRow(DetailsBorder, 2);
            Grid.SetColumn(DetailsBorder, 0);
            DetailsBorder.IsVisible = true;
            DetailsBorder.ZIndex = 0;
            DetailsBorder.BorderThickness = new Thickness(0, 1, 0, 0);
            ConfigureDetails(horizontalSplit: false);
        }
        else if (layout == "Right")
        {
            _offDetailsOpen = false;
            MainContentGrid.RowDefinitions = new RowDefinitions
            {
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
            };
            MainContentGrid.ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                    MinWidth = LayoutLimits.RightHistoryMinWidth,
                },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition
                {
                    Width = new GridLength(Math.Max(LayoutLimits.RightDetailsMinWidth, sizes?.RightDetailsWidth ?? 380)),
                    MinWidth = LayoutLimits.RightDetailsMinWidth,
                },
            };
            Grid.SetRow(HistoryGrid, 0);
            Grid.SetColumn(HistoryGrid, 0);
            HistoryDetailsSplitter.IsVisible = true;
            Grid.SetRow(HistoryDetailsSplitter, 0);
            Grid.SetColumn(HistoryDetailsSplitter, 1);
            ConfigureMainSplitter(columns: true);
            Grid.SetRow(DetailsBorder, 0);
            Grid.SetColumn(DetailsBorder, 2);
            DetailsBorder.IsVisible = true;
            DetailsBorder.ZIndex = 0;
            DetailsBorder.BorderThickness = new Thickness(0);
            ConfigureDetails(horizontalSplit: true);
        }
        else
        {
            MainContentGrid.RowDefinitions = new RowDefinitions
            {
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
            };
            MainContentGrid.ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                    MinWidth = LayoutLimits.HistoryMinWidth,
                },
            };
            Grid.SetRow(HistoryGrid, 0);
            Grid.SetColumn(HistoryGrid, 0);
            HistoryDetailsSplitter.IsVisible = false;
            Grid.SetRow(DetailsBorder, 0);
            Grid.SetColumn(DetailsBorder, 0);
            DetailsBorder.ZIndex = 1;
            DetailsBorder.IsVisible = _offDetailsOpen;
            DetailsBorder.BorderThickness = new Thickness(0);
            ConfigureDetails(horizontalSplit: false);
        }

        var mainRows = Math.Max(MainContentGrid.RowDefinitions.Count, 1);
        var mainColumns = Math.Max(MainContentGrid.ColumnDefinitions.Count, 1);
        Grid.SetRowSpan(ChangesOverlay, mainRows);
        Grid.SetColumnSpan(ChangesOverlay, mainColumns);
        Grid.SetRowSpan(FileHistoryOverlay, mainRows);
        Grid.SetColumnSpan(FileHistoryOverlay, mainColumns);

        OffDetailsBackButton.IsVisible = layout == "Off" && _offDetailsOpen;
        ApplyChangesLayout(sizes);
        UpdateCommitHeaderMaxHeight();
        _layoutApplied = true;
        UpdateResponsiveSidebar();
        EnforceLayoutConstraints();
    }

    private void OnOffDetailsBackClick(object? sender, RoutedEventArgs e)
    {
        _offDetailsOpen = false;
        ApplyLayout(_currentLayout);
    }

    private void ConfigureMainSplitter(bool columns)
    {
        HistoryDetailsSplitter.ResizeDirection = columns ? GridResizeDirection.Columns : GridResizeDirection.Rows;
        HistoryDetailsSplitter.Width = columns ? LayoutLimits.SplitterSize : double.NaN;
        HistoryDetailsSplitter.Height = columns ? double.NaN : LayoutLimits.SplitterSize;
        HistoryDetailsSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
        HistoryDetailsSplitter.VerticalAlignment = VerticalAlignment.Stretch;
    }

    private void OnHistoryDetailsSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        SaveSessionState();
    }

    private void ConfigureDetails(bool horizontalSplit)
    {
        var sizes = DataContext as MainWindowViewModel;
        if (horizontalSplit)
        {
            DetailsInnerGrid.RowDefinitions = new RowDefinitions
            {
                new RowDefinition
                {
                    Height = new GridLength(Math.Max(LayoutLimits.RightFilesMinHeight, sizes?.RightFilesHeight ?? 170)),
                    MinHeight = LayoutLimits.RightFilesMinHeight,
                },
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition
                {
                    Height = new GridLength(1, GridUnitType.Star),
                    MinHeight = LayoutLimits.DiffMinHeight,
                },
            };
            DetailsInnerGrid.ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            };
            Grid.SetRow(FilesBorder, 0);
            Grid.SetColumn(FilesBorder, 0);
            FilesBorder.BorderThickness = new Thickness(0, 0, 0, 1);
            Grid.SetRow(FilesDiffSplitter, 1);
            Grid.SetColumn(FilesDiffSplitter, 0);
            FilesDiffSplitter.ResizeDirection = GridResizeDirection.Rows;
            FilesDiffSplitter.Width = double.NaN;
            FilesDiffSplitter.Height = LayoutLimits.SplitterSize;
            Grid.SetRow(DiffGrid, 2);
            Grid.SetColumn(DiffGrid, 0);
        }
        else
        {
            var filesWidth = Math.Max(
                LayoutLimits.FilesMinWidth,
                (_currentLayout == "Off" ? sizes?.OffFilesWidth : sizes?.FilesWidth) ?? 320);
            DetailsInnerGrid.RowDefinitions = new RowDefinitions
            {
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
            };
            DetailsInnerGrid.ColumnDefinitions = new ColumnDefinitions
            {
                new ColumnDefinition
                {
                    Width = new GridLength(filesWidth),
                    MinWidth = LayoutLimits.FilesMinWidth,
                },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                    MinWidth = LayoutLimits.DiffMinWidth,
                },
            };
            Grid.SetRow(FilesBorder, 0);
            Grid.SetColumn(FilesBorder, 0);
            FilesBorder.BorderThickness = new Thickness(0, 0, 1, 0);
            Grid.SetRow(FilesDiffSplitter, 0);
            Grid.SetColumn(FilesDiffSplitter, 1);
            FilesDiffSplitter.ResizeDirection = GridResizeDirection.Columns;
            FilesDiffSplitter.Width = LayoutLimits.SplitterSize;
            FilesDiffSplitter.Height = double.NaN;
            Grid.SetRow(DiffGrid, 0);
            Grid.SetColumn(DiffGrid, 2);
        }

        FilesDiffSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
        FilesDiffSplitter.VerticalAlignment = VerticalAlignment.Stretch;
    }

    private double GetMainContentMinWidth() =>
        _currentLayout == "Right" ? LayoutLimits.RightLayoutMinWidth : LayoutLimits.HistoryMinWidth;

    private void EnforceLayoutConstraints()
    {
        if (_enforcingConstraints || !_layoutApplied)
        {
            return;
        }

        _enforcingConstraints = true;
        try
        {
            ClampWorkspaceColumns();
            ClampMainContent();
            ClampDetails();
            ClampChanges();
            ClampFileHistory();
        }
        finally
        {
            _enforcingConstraints = false;
        }
    }

    private void ClampWorkspaceColumns()
    {
        var columns = WorkspaceGrid.ColumnDefinitions;
        if (columns.Count == 0)
        {
            return;
        }

        var mainMinWidth = GetMainContentMinWidth();
        if (columns.Count == 1)
        {
            columns[0].MinWidth = mainMinWidth;
            return;
        }

        if (columns.Count < 3)
        {
            return;
        }

        columns[2].MinWidth = mainMinWidth;
        if (_currentSidebarMode != "Pinned")
        {
            return;
        }

        columns[0].MinWidth = LayoutLimits.SidebarMinWidth;
        if (!columns[0].Width.IsAbsolute)
        {
            return;
        }

        var available = WorkspaceGrid.Bounds.Width;
        var splitter = columns[1].ActualWidth > 0 ? columns[1].ActualWidth : LayoutLimits.SplitterSize;
        var maxSidebar = available > 0
            ? Math.Max(LayoutLimits.SidebarMinWidth, available - mainMinWidth - splitter)
            : double.PositiveInfinity;
        var current = columns[0].Width.Value;
        var clamped = Math.Clamp(current, LayoutLimits.SidebarMinWidth, maxSidebar);
        if (Math.Abs(current - clamped) > 0.5)
        {
            columns[0].Width = new GridLength(clamped);
        }
    }

    private void ClampMainContent()
    {
        if (_currentLayout == "Right" && MainContentGrid.ColumnDefinitions.Count >= 3)
        {
            var columns = MainContentGrid.ColumnDefinitions;
            columns[0].MinWidth = LayoutLimits.RightHistoryMinWidth;
            columns[2].MinWidth = LayoutLimits.RightDetailsMinWidth;
            if (!columns[2].Width.IsAbsolute)
            {
                return;
            }

            var available = MainContentGrid.Bounds.Width;
            if (available <= 0)
            {
                return;
            }

            var splitter = columns[1].ActualWidth > 0 ? columns[1].ActualWidth : LayoutLimits.SplitterSize;
            var maxRight = Math.Max(
                LayoutLimits.RightDetailsMinWidth,
                available - LayoutLimits.RightHistoryMinWidth - splitter);
            var current = columns[2].Width.Value;
            var clamped = Math.Clamp(current, LayoutLimits.RightDetailsMinWidth, maxRight);
            if (Math.Abs(current - clamped) > 0.5)
            {
                columns[2].Width = new GridLength(clamped);
            }
        }
        else if (_currentLayout == "Bottom" && MainContentGrid.RowDefinitions.Count >= 3)
        {
            var rows = MainContentGrid.RowDefinitions;
            rows[0].MinHeight = LayoutLimits.HistoryMinHeight;
            rows[2].MinHeight = LayoutLimits.DetailsMinHeight;
            if (!rows[2].Height.IsAbsolute)
            {
                return;
            }

            var available = MainContentGrid.Bounds.Height;
            if (available <= 0)
            {
                return;
            }

            var splitter = rows[1].ActualHeight > 0 ? rows[1].ActualHeight : LayoutLimits.SplitterSize;
            var maxDetails = Math.Max(
                LayoutLimits.DetailsMinHeight,
                Math.Min(available - LayoutLimits.HistoryMinHeight - splitter, available * 0.45));
            var current = rows[2].Height.Value;
            var clamped = Math.Clamp(current, LayoutLimits.DetailsMinHeight, maxDetails);
            if (Math.Abs(current - clamped) > 0.5)
            {
                rows[2].Height = new GridLength(clamped);
            }
        }
    }

    private double GetRequiredRightFilesHeight()
    {
        if (_currentLayout != "Right")
        {
            return LayoutLimits.RightFilesMinHeight;
        }

        var headerHeight = CommitHeaderBorder.Bounds.Height;
        if (double.IsNaN(headerHeight) || headerHeight <= 28)
        {
            return LayoutLimits.RightFilesMinHeight;
        }

        return Math.Max(LayoutLimits.RightFilesMinHeight, headerHeight + FilesChromeHeight);
    }

    private void ClampDetails()
    {
        var rows = DetailsInnerGrid.RowDefinitions;
        var columns = DetailsInnerGrid.ColumnDefinitions;
        if (rows.Count >= 3 && columns.Count == 1)
        {
            var filesMinHeight = GetRequiredRightFilesHeight();
            rows[0].MinHeight = filesMinHeight;
            rows[2].MinHeight = LayoutLimits.DiffMinHeight;
            if (!rows[0].Height.IsAbsolute)
            {
                return;
            }

            var available = DetailsInnerGrid.Bounds.Height;
            if (available <= 0)
            {
                return;
            }

            var splitter = rows[1].ActualHeight > 0 ? rows[1].ActualHeight : LayoutLimits.SplitterSize;
            var maxFiles = Math.Max(
                filesMinHeight,
                available - LayoutLimits.DiffMinHeight - splitter);
            var current = rows[0].Height.Value;
            var clamped = Math.Clamp(current, filesMinHeight, maxFiles);
            if (Math.Abs(current - clamped) > 0.5)
            {
                rows[0].Height = new GridLength(clamped);
            }

            return;
        }

        if (columns.Count >= 3 && rows.Count == 1)
        {
            columns[0].MinWidth = LayoutLimits.FilesMinWidth;
            columns[2].MinWidth = LayoutLimits.DiffMinWidth;
            if (!columns[0].Width.IsAbsolute)
            {
                return;
            }

            var available = DetailsInnerGrid.Bounds.Width;
            if (available <= 0)
            {
                return;
            }

            var splitter = columns[1].ActualWidth > 0 ? columns[1].ActualWidth : LayoutLimits.SplitterSize;
            var maxFiles = Math.Max(
                LayoutLimits.FilesMinWidth,
                available - LayoutLimits.DiffMinWidth - splitter);
            var current = columns[0].Width.Value;
            var clamped = Math.Clamp(current, LayoutLimits.FilesMinWidth, maxFiles);
            if (Math.Abs(current - clamped) > 0.5)
            {
                columns[0].Width = new GridLength(clamped);
            }
        }
    }

    private void ClampChanges()
    {
        if (ChangesGrid.ColumnDefinitions.Count < 3)
        {
            return;
        }

        var columns = ChangesGrid.ColumnDefinitions;
        columns[0].MinWidth = LayoutLimits.ChangesListMinWidth;
        columns[2].MinWidth = LayoutLimits.ChangesDiffMinWidth;
        if (!columns[0].Width.IsAbsolute)
        {
            return;
        }

        var available = ChangesGrid.Bounds.Width;
        if (available <= 0)
        {
            return;
        }

        var splitter = columns[1].ActualWidth > 0 ? columns[1].ActualWidth : LayoutLimits.SplitterSize;
        var maxList = Math.Max(
            LayoutLimits.ChangesListMinWidth,
            available - LayoutLimits.ChangesDiffMinWidth - splitter);
        var current = columns[0].Width.Value;
        var clamped = Math.Clamp(current, LayoutLimits.ChangesListMinWidth, maxList);
        if (Math.Abs(current - clamped) > 0.5)
        {
            columns[0].Width = new GridLength(clamped);
        }
    }

    private void ClampFileHistory()
    {
        if (FileHistoryGrid.ColumnDefinitions.Count < 3)
        {
            return;
        }

        var columns = FileHistoryGrid.ColumnDefinitions;
        columns[0].MinWidth = LayoutLimits.FileHistoryListMinWidth;
        columns[2].MinWidth = LayoutLimits.FileHistoryDiffMinWidth;
        if (!columns[0].Width.IsAbsolute)
        {
            return;
        }

        var available = FileHistoryGrid.Bounds.Width;
        if (available <= 0)
        {
            return;
        }

        var splitter = columns[1].ActualWidth > 0 ? columns[1].ActualWidth : LayoutLimits.SplitterSize;
        var maxList = Math.Max(
            LayoutLimits.FileHistoryListMinWidth,
            available - LayoutLimits.FileHistoryDiffMinWidth - splitter);
        var current = columns[0].Width.Value;
        var clamped = Math.Clamp(current, LayoutLimits.FileHistoryListMinWidth, maxList);
        if (Math.Abs(current - clamped) > 0.5)
        {
            columns[0].Width = new GridLength(clamped);
        }
    }

    private async void OnOpenRepositoryClick(object? sender, RoutedEventArgs e) =>
        await RunUiAsync(OpenRepositoryPickerAsync, "Open repository");

    private async Task OpenRepositoryPickerAsync()
    {
        var storageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storageProvider is null)
        {
            return;
        }

        var folders = await storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Open repository",
            AllowMultiple = false,
        });

        if (folders.Count == 0)
        {
            return;
        }

        var path = folders[0].Path.LocalPath;
        if (DataContext is MainWindowViewModel viewModel)
        {
            await viewModel.OpenRepositoryAsync(path);
        }
    }

    private void OnCloseTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RepoTabViewModel tab } && DataContext is MainWindowViewModel viewModel)
        {
            viewModel.CloseTab(tab);
        }
    }

    private void OnCloseTabMenuClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            CloseActiveTab(viewModel);
        }
    }

    private void OnTabContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control anchor
            || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        var tab = FindContextItem<RepoTabViewModel>(e.Source, null);
        if (tab is null)
        {
            return;
        }

        e.Handled = true;
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action, bool isEnabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = isEnabled };
            item.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(item);
        }

        AddAction("Rename tab...", () => RenameTabAsync(viewModel, tab));
        AddAction("Copy path", () => CopyTextAsync(tab.RepoPath));
        AddAction(PlatformText.ShowInFolder, () => RunShellActionAsync(PlatformText.ShowInFolder, () => _platformShell.OpenFolder(tab.RepoPath)));
        AddAction("Close", () =>
        {
            viewModel.CloseTab(tab);
            return Task.CompletedTask;
        });
        AddAction("Close other tabs", () =>
        {
            foreach (var other in viewModel.Tabs.Where(candidate => !ReferenceEquals(candidate, tab)).ToList())
            {
                viewModel.CloseTab(other);
            }

            return Task.CompletedTask;
        }, isEnabled: viewModel.Tabs.Count > 1);
        flyout.ShowAt(anchor, showAtPointer: true);
    }

    private async Task RenameTabAsync(MainWindowViewModel viewModel, RepoTabViewModel tab)
    {
        var current = viewModel.GetRepositorySettings(tab.RepoPath).DisplayName;
        var name = await new TextPromptDialog(
            "Rename tab",
            $"Tab name for '{tab.RepoPath}':",
            current).ShowDialog<string?>(this);
        if (name is null)
        {
            return;
        }

        viewModel.SetRepositoryDisplayName(tab.RepoPath, name);
    }

    private static void CloseActiveTab(MainWindowViewModel viewModel)
    {
        if (viewModel.ActiveTab is { } tab)
        {
            viewModel.CloseTab(tab);
        }
    }

    private static void SwitchTab(MainWindowViewModel viewModel, int direction)
    {
        var count = viewModel.Tabs.Count;
        if (count < 2)
        {
            return;
        }

        var index = viewModel.ActiveTab is { } active ? viewModel.Tabs.IndexOf(active) : -1;
        var next = index < 0 ? (direction >= 0 ? 0 : count - 1) : (index + direction + count) % count;
        viewModel.ActiveTab = viewModel.Tabs[next];
    }

    private async void OnRefreshClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel)
            {
                await RefreshActiveTabAsync(viewModel);
            }
        }, "Refresh");
    }

    private async Task RefreshActiveTabAsync(MainWindowViewModel viewModel)
    {
        if (viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        try
        {
            await tab.RefreshInfoAsync();
            tab.CancelHistoryLoad();
            App.FireAndForget(tab.LoadHistoryAsync(), "Load history");
            viewModel.StatusMessage = "Refreshed";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            await new ErrorDialog("Refresh failed", FormatError(exception)).ShowDialog(this);
        }
    }

    private async void OnKeyboardShortcutsClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            await new KeyboardShortcutsDialog().ShowDialog(this);
        }, "Keyboard shortcuts");
    }

    private async void OnAboutClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            var gitPath = (DataContext as MainWindowViewModel)?.GitPath;
            await new AboutDialog(gitPath, _platformShell).ShowDialog(this);
        }, "About Woodpile");
    }

    private async void OnSidebarKeyDown(object? sender, KeyEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            var focused = GetFocusedControl();
            if (FindVisualAncestor<TextBox>(focused) is not null)
            {
                return;
            }

            if (DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                || !viewModel.CanRunCommands)
            {
                return;
            }

            if (IsContextMenuKey(e))
            {
                var menuRow = FindSidebarRow(focused);
                if (menuRow is null)
                {
                    return;
                }

                CancelPendingBranchClick();
                if (menuRow.DataContext is BranchItem menuBranch && !string.IsNullOrEmpty(menuBranch.Name))
                {
                    e.Handled = true;
                    await ShowBranchContextMenuAsync(
                        menuRow,
                        menuBranch,
                        viewModel,
                        tab,
                        showAtPointer: false);
                }
                else if (menuRow.DataContext is SidebarRefItem refItem && !string.IsNullOrEmpty(refItem.Name))
                {
                    if (IsWithin(menuRow, RemoteBranchesList))
                    {
                        e.Handled = true;
                        await ShowRemoteBranchContextMenuAsync(
                            menuRow,
                            refItem,
                            tab,
                            showAtPointer: false);
                    }
                    else if (IsWithin(menuRow, TagsList))
                    {
                        e.Handled = true;
                        await ShowTagContextMenuAsync(
                            menuRow,
                            refItem,
                            viewModel,
                            tab,
                            showAtPointer: false);
                    }
                }
                else if (menuRow.DataContext is StashEntry menuStash && menuRow is Button stashButton)
                {
                    e.Handled = true;
                    ShowStashContextMenu(stashButton, menuStash, tab, showAtPointer: false);
                }

                return;
            }

            if (e.KeyModifiers != KeyModifiers.None)
            {
                return;
            }

            if (e.Key is Key.F2 or Key.Delete)
            {
                CancelPendingBranchClick();
                var row = FindSidebarRow(focused);
                if (row?.DataContext is BranchItem branch
                    && !branch.IsGroup
                    && !string.IsNullOrEmpty(branch.Name))
                {
                    if (e.Key == Key.F2)
                    {
                        e.Handled = true;
                        await RenameBranchWithPromptAsync(tab, branch);
                    }
                    else if (!branch.IsCurrent)
                    {
                        e.Handled = true;
                        await DeleteBranchWithConfirmationAsync(tab, branch);
                    }

                    return;
                }

                if (e.Key == Key.Delete
                    && row?.DataContext is SidebarRefItem refItem
                    && !refItem.IsGroup
                    && !string.IsNullOrEmpty(refItem.Name))
                {
                    if (IsWithin(row, RemoteBranchesList))
                    {
                        e.Handled = true;
                        await DeleteRemoteBranchWithConfirmationAsync(tab, refItem.Name);
                    }
                    else if (IsWithin(row, TagsList))
                    {
                        e.Handled = true;
                        await DeleteTagWithDialogAsync(viewModel, tab, refItem.Name);
                    }
                }

                return;
            }

            if (e.Key is Key.Left or Key.Right)
            {
                var navigationRow = FindSidebarRow(focused);
                if (navigationRow is ListBoxItem navigationItem && FindOwningRefList(navigationItem) is { } list)
                {
                    e.Handled = true;
                    HandleSidebarExpandKey(tab, list, navigationItem, e.Key);
                }

                return;
            }

            if (e.Key == Key.Space)
            {
                var spaceRow = FindSidebarRow(focused);
                if (spaceRow is ListBoxItem spaceItem && FindOwningRefList(spaceItem) is { } spaceList && IsSidebarGroupItem(spaceItem.DataContext))
                {
                    e.Handled = true;
                    ToggleSidebarGroup(tab, spaceList, spaceItem.DataContext);
                }

                return;
            }

            if (e.Key is not (Key.Up or Key.Down or Key.Enter))
            {
                return;
            }

            var current = FindSidebarRow(focused);
            if (e.Key == Key.Enter)
            {
                if (current is null || !current.IsEffectivelyEnabled)
                {
                    return;
                }

                e.Handled = true;
                CancelPendingBranchClick();
                if (current is ListBoxItem { DataContext: BranchItem enterBranch } && enterBranch.IsGroup)
                {
                    ToggleSidebarGroup(tab, LocalBranchesList, enterBranch);
                    return;
                }

                if (current is ListBoxItem { DataContext: SidebarRefItem enterRef } enterItem && enterRef.IsGroup)
                {
                    if (FindOwningRefList(enterItem) is { } groupList)
                    {
                        ToggleSidebarGroup(tab, groupList, enterRef);
                    }

                    return;
                }

                if (current is ListBoxItem { DataContext: BranchItem enterBranchLeaf }
                    && !string.IsNullOrWhiteSpace(enterBranchLeaf.Name))
                {
                    await ActivateBranchAsync(viewModel, tab, enterBranchLeaf);
                    return;
                }

                if (current is ListBoxItem { DataContext: SidebarRefItem enterRefLeaf }
                    && !string.IsNullOrEmpty(enterRefLeaf.Name))
                {
                    if (IsWithin(current, RemoteBranchesList))
                    {
                        await CheckoutRemoteBranchWithDialogAsync(tab, enterRefLeaf.Name);
                    }
                    else if (IsWithin(current, TagsList) && !string.IsNullOrEmpty(enterRefLeaf.Sha))
                    {
                        await CheckoutTagDetachedAsync(tab, enterRefLeaf.Name, enterRefLeaf.Sha);
                    }

                    return;
                }

                if (current is not Button currentButton)
                {
                    return;
                }

                if (currentButton.DataContext is SubmoduleItem submodule)
                {
                    App.FireAndForget(OpenSubmoduleAsync(viewModel, tab, submodule), "Open submodule");
                    return;
                }

                var wasChangesView = tab.IsChangesView;
                currentButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, currentButton));
                if (!wasChangesView && tab.IsChangesView)
                {
                    DispatcherTimer.RunOnce(FocusChangesList, TimeSpan.FromMilliseconds(100));
                }

                return;
            }

            CancelPendingBranchClick();
            var delta = e.Key == Key.Down ? 1 : -1;
            if (current is ListBoxItem currentListItem
                && FindOwningRefList(currentListItem) is { } ownerList
                && FindAdjacentRefListItem(ownerList, currentListItem, delta) is { } adjacentItem)
            {
                e.Handled = true;
                SelectAndFocusListRow(adjacentItem, NavigationMethod.Directional);
                if (adjacentItem.DataContext is BranchItem targetBranch
                    && !targetBranch.IsGroup
                    && !string.IsNullOrWhiteSpace(targetBranch.Name))
                {
                    await FocusBranchFromListAsync(tab, targetBranch);
                }

                return;
            }

            var rows = GetOrderedSidebarFocusRows();
            if (rows.Count == 0)
            {
                e.Handled = true;
                return;
            }

            var index = current is null ? -1 : rows.IndexOf(current);
            var next = e.Key == Key.Down
                ? (index < 0 ? 0 : Math.Min(index + 1, rows.Count - 1))
                : (index < 0 ? rows.Count - 1 : Math.Max(index - 1, 0));
            e.Handled = true;
            var target = rows[next];
            if (target is ListBoxItem listItem)
            {
                SelectAndFocusListRow(listItem, NavigationMethod.Directional);
                if (listItem.DataContext is BranchItem targetBranch
                    && !targetBranch.IsGroup
                    && !string.IsNullOrWhiteSpace(targetBranch.Name))
                {
                    await FocusBranchFromListAsync(tab, targetBranch);
                }

                return;
            }

            target.Focus(NavigationMethod.Directional);
            target.BringIntoView();
        }, "Sidebar action");
    }

    private bool IsSidebarFocusRow(Control control) =>
        control.Focusable
        && control.IsEffectivelyVisible
        && control.IsEffectivelyEnabled
        && ((control is Button && !IsInRefList(control))
            || (control is ListBoxItem { DataContext: BranchItem { IsGroup: false } }
                && IsWithin(control, LocalBranchesList))
            || (control is ListBoxItem { DataContext: SidebarRefItem { IsGroup: false } }
                && (IsWithin(control, RemoteBranchesList) || IsWithin(control, TagsList))));

    private bool IsInRefList(Control control) =>
        IsWithin(control, LocalBranchesList)
        || IsWithin(control, RemoteBranchesList)
        || IsWithin(control, TagsList);

    private ListBox? FindOwningRefList(ListBoxItem item)
    {
        for (Visual? parent = item.GetVisualParent(); parent is not null; parent = parent.GetVisualParent())
        {
            if (parent is ListBox list
                && (ReferenceEquals(list, LocalBranchesList)
                    || ReferenceEquals(list, RemoteBranchesList)
                    || ReferenceEquals(list, TagsList)))
            {
                return list;
            }
        }

        return null;
    }

    private static ListBoxItem? FindAdjacentRefListItem(ListBox list, ListBoxItem current, int delta)
    {
        var index = list.IndexFromContainer(current);
        if (index < 0 && current.DataContext is not null)
        {
            index = list.Items.IndexOf(current.DataContext);
        }

        for (var i = index + delta; i >= 0 && i < list.ItemCount; i += delta)
        {
            var item = list.Items[i];
            var isFocusableItem = item is BranchItem { IsGroup: false }
                || item is SidebarRefItem { IsGroup: false };
            if (!isFocusableItem || item is null)
            {
                continue;
            }

            list.SelectedItem = item;
            list.ScrollIntoView(item);
            if (list.ContainerFromItem(item) is ListBoxItem container)
            {
                return container;
            }
        }

        return null;
    }

    private List<Control> GetOrderedSidebarFocusRows()
    {
        var entries = new List<(Control Control, double Y, double X)>();
        foreach (var control in SidebarBorder.GetVisualDescendants().OfType<Control>().Where(IsSidebarFocusRow))
        {
            if (control.TranslatePoint(default, SidebarContentGrid) is { } position)
            {
                entries.Add((control, position.Y, position.X));
            }
        }

        return entries
            .OrderBy(entry => entry.Y)
            .ThenBy(entry => entry.X)
            .Select(entry => entry.Control)
            .ToList();
    }

    private Control? GetFocusedControl() =>
        TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;

    private bool IsFocusInside(Control control) =>
        GetFocusedControl() is { } focused && IsWithin(focused, control);

    private static T? FindVisualAncestor<T>(Control? control) where T : Control
    {
        for (Visual? visual = control; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is T match)
            {
                return match;
            }
        }

        return null;
    }

    private static void SelectAndFocusListRow(ListBoxItem item, NavigationMethod method)
    {
        for (Visual? parent = item.GetVisualParent(); parent is not null; parent = parent.GetVisualParent())
        {
            if (parent is ListBox list)
            {
                list.SelectedItem = item.DataContext;
                break;
            }
        }

        item.Focus(method);
        item.BringIntoView();
    }

    private void RestoreLocalBranchSelection(string branchName)
    {
        BranchItem? item = null;
        foreach (var candidate in LocalBranchesList.Items)
        {
            if (candidate is BranchItem branch
                && !branch.IsGroup
                && string.Equals(branch.Name, branchName, StringComparison.Ordinal))
            {
                item = branch;
                break;
            }
        }

        if (item is null)
        {
            return;
        }

        LocalBranchesList.SelectedItem = item;
        if (LocalBranchesList.ContainerFromItem(item) is { } container)
        {
            container.Focus(NavigationMethod.Directional);
            container.BringIntoView();
        }
    }

    private async Task FocusBranchFromListAsync(RepoTabViewModel tab, BranchItem branch)
    {
        var focusWasInList = IsFocusInside(LocalBranchesList);
        await tab.FocusBranchAsync(branch.Name);
        if (!focusWasInList)
        {
            return;
        }

        var focused = GetFocusedControl();
        if (focused is null || IsWithin(focused, LocalBranchesList))
        {
            RestoreLocalBranchSelection(branch.Name);
        }
    }

    private static bool IsContextMenuKey(KeyEventArgs e) =>
        (e.Key == Key.Apps && e.KeyModifiers == KeyModifiers.None)
        || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift);

    private static bool IsWithin(Control? control, Control ancestor)
    {
        Visual? current = control;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = current.GetVisualParent();
        }

        return false;
    }

    private async void OnHistoryKeyDown(object? sender, KeyEventArgs e)
    {
        if (!IsContextMenuKey(e)
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        if (focused is TextBox)
        {
            return;
        }

        var commit = focused is null ? null : FindContextItem<HistoryRow>(focused, null);
        commit ??= tab.SelectedCommit;
        if (commit is null)
        {
            return;
        }

        e.Handled = true;
        await RunUiAsync(
            () => ShowHistoryContextMenuAsync(focused ?? HistoryList, commit, viewModel, tab, showAtPointer: false),
            "Commit actions");
    }

    private static Control? FindSidebarRow(Control? focused)
    {
        if (focused is null)
        {
            return null;
        }

        for (Visual? visual = focused; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is ListBoxItem { DataContext: BranchItem or SidebarRefItem } listBoxItem)
            {
                return listBoxItem;
            }

            if (visual is Button parentButton)
            {
                return parentButton;
            }
        }

        if (focused is ListBoxItem or ListBox)
        {
            return focused.GetVisualDescendants()
                .OfType<Button>()
                .FirstOrDefault(button => button.IsEffectivelyVisible);
        }

        return null;
    }

    private static void ApplyPlatformMenuGestures(ItemCollection items)
    {
        foreach (var item in items.OfType<MenuItem>())
        {
            if (item.InputGesture is { } gesture && gesture.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                item.InputGesture = new KeyGesture(
                    gesture.Key,
                    (gesture.KeyModifiers & ~KeyModifiers.Control) | KeyModifiers.Meta);
            }

            ApplyPlatformMenuGestures(item.Items);
        }
    }

    private async void OnShowCurrentBranchClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is ToggleButton toggle)
            {
                toggle.IsChecked = true;
            }

            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await tab.SetHistoryScopeAsync(false);
            }
        }, "History scope");
    }

    private async void OnShowAllBranchesClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is ToggleButton toggle)
            {
                toggle.IsChecked = true;
            }

            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await tab.SetHistoryScopeAsync(true);
            }
        }, "History scope");
    }

    private void OnDiffModeInlineClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.SetDiffMode(DiffViewMode.Inline);
        }
    }

    private void OnDiffModeSideBySideClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.SetDiffMode(DiffViewMode.SideBySide);
        }
    }

    private void OnWorkingDiffHunksClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.SetWorkingDiffMode(lines: false);
        }
    }

    private void OnWorkingDiffLinesClick(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            toggle.IsChecked = true;
        }

        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.SetWorkingDiffMode(lines: true);
        }
    }

    private void OnCommitFileContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control anchor
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        var file = FindContextItem(e.Source, tab.SelectedCommitFile);
        if (file is null)
        {
            return;
        }

        e.Handled = true;
        var selected = tab.SelectedCommitFiles;
        if (selected.Count == 0 || !selected.Contains(file))
        {
            SelectSingleCommitFile(tab, file);
            selected = [file];
        }

        if (selected.Count > 1)
        {
            ShowMultiCommitFileContextMenu(anchor, tab, selected, viewModel);
        }
        else
        {
            ShowFileContextMenu(anchor, tab, file.Path, viewModel, comparison: tab.IsComparingCommits);
        }
    }

    private void OnChangeFileContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control anchor
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        var file = FindContextItem(e.Source, tab.SelectedChange);
        if (file is null)
        {
            return;
        }

        e.Handled = true;
        var selected = tab.SelectedChanges;
        if (selected.Count == 0 || !selected.Contains(file))
        {
            SelectSingleChangeItem(tab, file);
            selected = [file];
        }

        if (selected.Count > 1)
        {
            ShowMultiChangeContextMenu(anchor, tab, selected);
        }
        else
        {
            ShowFileContextMenu(anchor, tab, file.Path, viewModel, file);
        }
    }

    private void SelectSingleCommitFile(RepoTabViewModel tab, CommitFileItem file)
    {
        CommitFilesList.UnselectAll();
        CommitFilesList.SelectedItem = file;
        tab.SetSelectedCommitFiles([file]);
    }

    private void SelectSingleChangeItem(RepoTabViewModel tab, FileChangeItem file)
    {
        StagedChangesList.UnselectAll();
        UnstagedChangesList.UnselectAll();
        var list = file.IsStaged ? StagedChangesList : UnstagedChangesList;
        var target = list.Items.OfType<FileChangeItem>()
            .FirstOrDefault(item => item.IsStaged == file.IsStaged && string.Equals(item.Path, file.Path, StringComparison.Ordinal))
            ?? file;
        list.SelectedItem = target;
        tab.SetSelectedChanges([target], target);
    }

    private void ShowMultiCommitFileContextMenu(
        Control anchor,
        RepoTabViewModel tab,
        IReadOnlyList<CommitFileItem> files,
        MainWindowViewModel viewModel)
    {
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action, bool isEnabled = true)
        {
            var menuItem = new MenuItem { Header = header, IsEnabled = isEnabled };
            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        flyout.Items.Add(new MenuItem { Header = "File history", IsEnabled = false });
        var openEditorLabel = PlatformText.OpenInEditor(viewModel.EditorCommand);
        AddAction(
            openEditorLabel,
            () => RunShellActionAsync(openEditorLabel, () =>
            {
                foreach (var file in files)
                {
                    _platformShell.OpenInEditor(viewModel.EditorCommand, ToRepoFullPath(tab, file.Path));
                }
            }),
            files.Count <= 10);
        AddAction(
            "Copy paths",
            () => CopyTextAsync(string.Join(Environment.NewLine, files.Select(file => file.Path))));
        flyout.ShowAt(anchor, showAtPointer: true);
    }

    private void ShowMultiChangeContextMenu(
        Control anchor,
        RepoTabViewModel tab,
        IReadOnlyList<FileChangeItem> items)
    {
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action)
        {
            var menuItem = new MenuItem { Header = header };
            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        AddAction(items.All(item => item.IsStaged) ? "Unstage" : "Stage", () => ToggleStageFilesAsync(tab, items));
        if (items.All(item => item.Status == '?'))
        {
            AddAction($"Delete {items.Count} files\u2026", () => DiscardSelectedChangeAsync(tab, items));
        }
        else
        {
            AddAction($"Discard {items.Count} files\u2026", () => DiscardSelectedChangeAsync(tab, items));
        }

        AddAction(
            "Copy paths",
            () => CopyTextAsync(string.Join(Environment.NewLine, items.Select(item => item.Path))));
        flyout.ShowAt(anchor, showAtPointer: true);
    }

    private static string ToRepoFullPath(RepoTabViewModel tab, string path) =>
        Path.Combine(
            tab.RepoPath,
            path.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    private static T? FindContextItem<T>(object? source, T? fallback) where T : class
    {
        if (source is Visual visual)
        {
            for (var current = visual; current is not null; current = current.GetVisualParent())
            {
                if (current.DataContext is T item)
                {
                    return item;
                }
            }
        }

        return fallback;
    }

    private void ShowFileContextMenu(
        Control anchor,
        RepoTabViewModel tab,
        string path,
        MainWindowViewModel viewModel,
        FileChangeItem? change = null,
        bool comparison = false)
    {
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action)
        {
            var menuItem = new MenuItem { Header = header };
            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        var fullPath = ToRepoFullPath(tab, path);
        AddAction("File history", () => tab.OpenFileHistoryAsync(path));
        var openEditorLabel = PlatformText.OpenInEditor(viewModel.EditorCommand);
        AddAction(openEditorLabel, () => RunShellActionAsync(openEditorLabel, () => _platformShell.OpenInEditor(viewModel.EditorCommand, fullPath)));
        if (!comparison)
        {
            AddAction(PlatformText.ShowInFolder, () => RunShellActionAsync(PlatformText.ShowInFolder, () =>
            {
                var folder = Directory.Exists(fullPath)
                    ? fullPath
                    : Path.GetDirectoryName(fullPath) ?? tab.RepoPath;
                _platformShell.OpenFolder(folder);
            }));
        }
        AddAction("Copy path", () => CopyTextAsync(path));
        if (change is not null)
        {
            AddAction(
                change.Status == '?' ? "Delete" : "Discard changes...",
                () => DiscardSelectedChangeAsync(tab, [change]));
        }

        flyout.ShowAt(anchor, showAtPointer: true);
    }

    private void OnCloseFileHistoryClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            tab.CloseFileHistory();
        }
    }

    private async void OnFileHistorySelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not ListBox list || DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            var selected = new List<FileHistoryEntry>();
            if (list.SelectedItems is not null)
            {
                foreach (var item in list.SelectedItems)
                {
                    if (item is FileHistoryEntry entry)
                    {
                        selected.Add(entry);
                    }
                }
            }

            await tab.ShowFileHistorySelectionAsync(selected);
        }, "File history");
    }

    private void OnWorktreeContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { DataContext: WorktreeItem item } button
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        e.Handled = true;
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action)
        {
            var menuItem = new MenuItem { Header = header };
            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        void AddCommand(
            string header,
            Func<Action<string>, CancellationToken, Task<string?>> action,
            bool closeOnSuccess = false)
        {
            var menuItem = new MenuItem { Header = header };
            menuItem.Click += async (_, _) => await RunUiAsync(
                () => ExecuteCommandAsync(tab, header, action, closeOnSuccess: closeOnSuccess),
                header);
            flyout.Items.Add(menuItem);
        }

        AddAction("Open tab", () => viewModel.OpenWorktreeTabAsync(item.Path));
        AddAction(PlatformText.OpenInFolder, () => RunShellActionAsync(PlatformText.OpenInFolder, () => _platformShell.OpenFolder(item.Path)));
        var openEditorLabel = PlatformText.OpenInEditor(viewModel.EditorCommand);
        AddAction(openEditorLabel, () => RunShellActionAsync(openEditorLabel, () => _platformShell.OpenInEditor(viewModel.EditorCommand, item.Path)));
        AddAction("Open terminal", () => RunShellActionAsync("Open terminal", () => _platformShell.OpenTerminal(item.Path, viewModel.TerminalCommand)));
        if (!string.IsNullOrEmpty(item.BranchName) && !string.Equals(item.BranchName, tab.BranchName, StringComparison.Ordinal))
        {
            AddCommand(
                $"Merge {item.BranchName} into current",
                (output, token) => tab.MergeBranchAsync(item.BranchName, false, output, token));
        }

        if (!item.IsMain && !string.IsNullOrEmpty(item.BranchName))
        {
            AddAction("Show diff against base", () => ShowWorktreeDiffAsync(tab, item));
        }

        AddAction("Edit labels...", () => EditWorktreeMetadataAsync(viewModel, tab, item));
        if (!item.IsMain && !item.IsPrunable)
        {
            AddCommand(
                item.IsLocked ? "Unlock worktree" : "Lock worktree",
                (output, token) => tab.SetWorktreeLockedAsync(item.Path, !item.IsLocked, output, token),
                closeOnSuccess: true);
        }

        if (tab.HasPrunableWorktrees)
        {
            AddCommand("Prune missing worktrees", (output, token) => tab.PruneWorktreesAsync(output, token));
        }

        if (!item.IsMain && !item.IsPrunable)
        {
            AddAction("Delete worktree...", () => DeleteWorktreeWithDialogAsync(viewModel, tab, item));
        }

        flyout.ShowAt(button, showAtPointer: true);
    }

    private async Task RunShellActionAsync(string title, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            await new ErrorDialog(title, exception.Message).ShowDialog(this);
        }
    }

    private async Task EditWorktreeMetadataAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, WorktreeItem item)
    {
        await RunUiAsync(async () =>
        {
            var operations = new WorktreeOps(tab.Session.Runner);
            var current = await operations.ReadMetadataAsync(item.Path);
            var result = await new WorktreeMetadataDialog(current).ShowDialog<WorktreeMetadata?>(this);
            if (result is null)
            {
                return;
            }

            try
            {
                await tab.RunMutatingAsync(async token =>
                {
                    await operations.WriteMetadataAsync(item.Path, result, token);
                    if (!string.IsNullOrEmpty(item.BranchName))
                    {
                        await operations.SetBranchDescriptionAsync(item.Path, item.BranchName, result.Task, token);
                    }
                }, CancellationToken.None);

                await tab.RefreshInfoAsync();
                tab.CancelHistoryLoad();
                App.FireAndForget(tab.LoadHistoryAsync(), "Load history");
                viewModel.StatusMessage = $"Worktree labels updated: {item.Name}";
            }
            catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                await new ErrorDialog("Worktree labels", FormatError(exception)).ShowDialog(this);
            }
        }, "Worktree labels");
    }

    private async void OnPruneWorktreesClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await ExecuteCommandAsync(tab, "Prune worktrees", (output, token) => tab.PruneWorktreesAsync(output, token));
            }
        }, "Prune worktrees");
    }

    private async Task DeleteWorktreeWithDialogAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, WorktreeItem item)
    {
        await RunUiAsync(async () =>
        {
            var operations = new WorktreeOps(tab.Session.Runner);
            var changesCount = item.ChangesCount;
            string? baseBranch = null;
            string? mainPath = null;
            try
            {
                var worktrees = await operations.ListAsync(tab.RepoPath);
                var mainWorktree = worktrees.FirstOrDefault(worktree => worktree.IsMain);
                baseBranch = mainWorktree?.Branch;
                mainPath = mainWorktree?.Path;
            }
            catch (GitException exception)
            {
                (Application.Current as App)?.LogCritical("Delete worktree: list worktrees", exception);
            }

            if (string.IsNullOrWhiteSpace(baseBranch))
            {
                baseBranch = "HEAD";
            }

            mainPath = string.IsNullOrWhiteSpace(mainPath) ? GetMainRepositoryPath(tab) : mainPath;

            var branch = string.IsNullOrWhiteSpace(item.BranchName) ? null : item.BranchName;
            var branchMerged = branch is not null
                && await operations.IsBranchMergedAsync(tab.RepoPath, branch, baseBranch);
            try
            {
                var status = await operations.ReadStatusAsync(item.Path);
                changesCount = status.Changes.Count;
            }
            catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or DirectoryNotFoundException or System.ComponentModel.Win32Exception)
            {
                (Application.Current as App)?.LogCritical("Delete worktree: read status", exception);
            }

            var result = await new DeleteWorktreeDialog(item.Name, item.Path, changesCount, branch, branchMerged, baseBranch, item.IsLocked)
                .ShowDialog<DeleteWorktreeDialogResult?>(this);
            if (result is null)
            {
                return;
            }

            // Run the removal on the main repository tab. Closing the deleted worktree's own tab cancels its progress.
            await viewModel.OpenRepositoryAsync(mainPath);
            var commandTab = viewModel.Tabs.FirstOrDefault(candidate => PathsEqual(candidate.RepoPath, mainPath));
            if (commandTab is null)
            {
                return;
            }

            await ExecuteCommandAsync(
                commandTab,
                "Remove worktree",
                (output, token) => RemoveWorktreeAsync(viewModel, commandTab, item, result, output, token),
                closeOnSuccess: true);
        }, "Remove worktree");
    }

    private static string GetMainRepositoryPath(RepoTabViewModel tab)
    {
        var commonDir = tab.Session.CommonDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(
                Path.GetFileName(commonDir),
                ".git",
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            return Path.GetDirectoryName(commonDir) ?? tab.RepoPath;
        }

        return tab.RepoPath;
    }

    private async Task<string?> RemoveWorktreeAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel sourceTab,
        WorktreeItem item,
        DeleteWorktreeDialogResult request,
        Action<string> output,
        CancellationToken token)
    {
        try
        {
            var operations = new WorktreeOps(sourceTab.Session.Runner);
            string mainPath;
            try
            {
                var worktrees = await operations.ListAsync(sourceTab.RepoPath, token);
                mainPath = worktrees.FirstOrDefault(worktree => worktree.IsMain)?.Path ?? sourceTab.RepoPath;
            }
            catch (GitException exception)
            {
                (Application.Current as App)?.LogCritical("Remove worktree: list worktrees", exception);
                mainPath = sourceTab.RepoPath;
            }

            sourceTab.StopWorktreeMonitor(item.Path);
            viewModel.CloseTabsForPath(item.Path);
            await sourceTab.RunMutatingAsync(async queuedToken =>
            {
                try
                {
                    await operations.RemoveAsync(mainPath, item.Path, request.Force, output, cancellationToken: queuedToken);
                }
                catch (GitException exception) when (!request.Force
                    && exception.StandardError.Contains("working trees containing submodules cannot be moved or removed", StringComparison.OrdinalIgnoreCase))
                {
                    // Git refuses to remove a worktree that has submodules unless --force is used, even when it is clean.
                    var status = await operations.ReadStatusAsync(item.Path, queuedToken);
                    if (status.Changes.Count > 0)
                    {
                        throw;
                    }

                    await operations.RemoveAsync(mainPath, item.Path, force: true, output, cancellationToken: queuedToken);
                }

                if (request.DeleteBranch && !string.IsNullOrWhiteSpace(item.BranchName))
                {
                    await new BranchOps(sourceTab.Session.Runner).DeleteAsync(mainPath, item.BranchName, force: false, output, cancellationToken: queuedToken);
                }
            }, token);

            var remainingTabs = viewModel.Tabs
                .Where(tab => PathsEqual(tab.Session.CommonDir, sourceTab.Session.CommonDir)
                    && !PathsEqual(tab.RepoPath, item.Path))
                .ToList();
            foreach (var remaining in remainingTabs)
            {
                try
                {
                    await remaining.RefreshInfoAsync(token);
                    remaining.CancelHistoryLoad();
                    App.FireAndForget(remaining.LoadHistoryAsync(), "Load history");
                }
                catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    (Application.Current as App)?.LogCritical("Remove worktree: refresh remaining tabs", exception);
                }
            }

            return null;
        }
        catch (GitException exception)
        {
            var error = exception.StandardError.Trim();
            return error.Length > 0 ? error : exception.Message;
        }
        catch (InvalidOperationException exception)
        {
            return exception.Message;
        }
        catch (ArgumentException exception)
        {
            return exception.Message;
        }
    }

    private async Task ShowWorktreeDiffAsync(RepoTabViewModel tab, WorktreeItem item)
    {
        var operations = new WorktreeOps(tab.Session.Runner);
        try
        {
            var worktrees = await operations.ListAsync(tab.RepoPath);
            var baseBranch = worktrees.FirstOrDefault(worktree => worktree.IsMain)?.Branch;
            if (string.IsNullOrWhiteSpace(baseBranch))
            {
                baseBranch = "HEAD";
            }

            await ShowBranchDiffAsync(
                tab,
                baseBranch,
                item.BranchName,
                "Worktree branch diff",
                "Worktree diff");
        }
        catch (GitException exception)
        {
            await new ErrorDialog("Worktree diff", FormatError(exception)).ShowDialog(this);
        }
    }

    private async Task ShowBranchDiffAsync(
        RepoTabViewModel tab,
        string baseBranch,
        string branchName,
        string title,
        string errorTitle)
    {
        try
        {
            var files = await new WorktreeOps(tab.Session.Runner)
                .ReadBranchDiffAsync(tab.RepoPath, baseBranch, branchName);
            var lines = new List<DiffLine>();
            foreach (var file in files)
            {
                if (file.IsBinary)
                {
                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, $"{file.NewPath} (binary file)"));
                    continue;
                }

                foreach (var hunk in file.Hunks)
                {
                    lines.AddRange(hunk.Lines);
                }
            }

            if (lines.Count == 0)
            {
                lines.Add(new DiffLine(DiffLineKind.Context, null, null, "No differences against base."));
            }

            var header = $"{baseBranch}...{branchName} · {files.Count} file(s)";
            await new DiffPreviewDialog(title, header, lines).ShowDialog(this);
        }
        catch (GitException exception)
        {
            await new ErrorDialog(errorTitle, FormatError(exception)).ShowDialog(this);
        }
    }

    private static bool PathsEqual(string first, string second) => string.Equals(
        NormalizePathForCompare(first),
        NormalizePathForCompare(second),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string NormalizePathForCompare(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private async Task<string?> RunProgressCommandAsync(
        RepoTabViewModel tab,
        string title,
        Func<Action<string>, CancellationToken, Task<string?>> action,
        string? detail = null,
        bool closeOnSuccess = false)
    {
        var progress = tab.Progress;
        if (progress.IsRunning)
        {
            return "Another operation is already running.";
        }

        var viewModel = DataContext as MainWindowViewModel;
        progress.ShowOutput = viewModel?.ShowFullOutput ?? false;
        progress.Begin(title, detail ?? string.Empty);
        string? error = null;
        try
        {
            error = await action(progress.Append, progress.Cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            error = "Operation cancelled.";
        }
        catch (GitException exception)
        {
            error = FormatError(exception);
        }
        catch (Exception exception)
        {
            (Application.Current as App)?.LogCritical(title, exception);
            error = exception.Message;
        }
        finally
        {
            progress.Complete(error);
            if (!string.IsNullOrEmpty(error))
            {
                progress.Title = FailedProgressTitle(title);
            }
        }

        if (string.IsNullOrEmpty(error) && (!progress.ShowOutput || closeOnSuccess))
        {
            progress.Dismiss();
        }

        return error;
    }

    private static string FailedProgressTitle(string title) => title switch
    {
        "Pushing" => "Push failed",
        "Pulling" => "Pull failed",
        "Fetching" => "Fetch failed",
        "Committing" => "Commit failed",
        _ => title.EndsWith(" failed", StringComparison.OrdinalIgnoreCase) ? title : $"{title} failed",
    };

    private async Task<string?> ExecuteCommandAsync(
        RepoTabViewModel tab,
        string title,
        Func<Action<string>, CancellationToken, Task<string?>> action,
        string? detail = null,
        bool closeOnSuccess = false)
    {
        return await RunProgressCommandAsync(tab, title, action, detail, closeOnSuccess);
    }

    private void OnProgressOverlaySizeChanged(object? sender, SizeChangedEventArgs e)
    {
        ProgressCard.Width = ProgressSheetWidth.For(e.NewSize.Width);
    }

    private void OnProgressOverlayPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != IsVisibleProperty)
        {
            return;
        }

        if (ProgressOverlay.IsVisible)
        {
            var focused = GetFocusedControl();
            if (focused is not null && !IsWithin(focused, ProgressOverlay))
            {
                _focusBeforeProgress = focused;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (ProgressOverlay.IsVisible)
                {
                    (ProgressCancelButton.IsVisible ? ProgressCancelButton : ProgressCloseButton).Focus();
                }
            });
            return;
        }

        var target = _focusBeforeProgress;
        _focusBeforeProgress = null;
        if (target is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (target.IsEffectivelyEnabled && target.IsEffectivelyVisible)
            {
                target.Focus();
            }
        });
    }

    private void OnProgressCancelButtonPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != IsVisibleProperty || ProgressCancelButton.IsVisible || !ProgressCancelButton.IsFocused)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (ProgressOverlay.IsVisible)
            {
                ProgressCloseButton.Focus();
            }
        });
    }

    private void ScrollProgressLogToEndOnLayout()
    {
        if (!_scrollProgressLogToEnd || !ProgressLogBox.IsVisible)
        {
            return;
        }

        var scrollViewer = ProgressLogBox.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (scrollViewer is null || scrollViewer.Extent.Height <= 0)
        {
            return;
        }

        var maxOffset = Math.Max(0, scrollViewer.Extent.Height - scrollViewer.Viewport.Height);
        if (Math.Abs(scrollViewer.Offset.Y - maxOffset) > 0.5)
        {
            scrollViewer.Offset = new Vector(scrollViewer.Offset.X, maxOffset);
        }

        _scrollProgressLogToEnd = false;
    }

    private async void OnProgressCopyOutputClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await CopyTextAsync(tab.Progress.Log);
            }
        }, "Copy output");
    }

    private void OnProgressCancelClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.Progress.Cancel();
        }
    }

    private void OnProgressCloseClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.Progress.Dismiss();
        }
    }

    private void OnProgressShowOutputChanged(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { Progress: { } progress }
            && sender is CheckBox checkBox)
        {
            // On an error the output is shown automatically; do not store that as the user preference.
            if (progress.HasError)
            {
                return;
            }

            var value = checkBox.IsChecked == true;
            if (value == viewModel.ShowFullOutput)
            {
                return;
            }

            viewModel.ShowFullOutput = value;
            viewModel.PersistPreferences();
        }
    }

    private Task RunUiAsync(Func<Task> action, string what) =>
        UiErrorBoundary.RunUiAsync(this, action, what);

    private async Task RunQuietAsync(RepoTabViewModel tab, string title, Func<CancellationToken, Task> action)
    {
        var status = $"{title}…";
        var version = ++_quietStatusVersion;
        if (DataContext is MainWindowViewModel viewModel && ReferenceEquals(viewModel.ActiveTab, tab))
        {
            viewModel.StatusMessage = status;
        }

        try
        {
            await action(CancellationToken.None);
        }
        catch (GitException exception)
        {
            await RefreshAfterQuietErrorAsync(tab);
            await new ErrorDialog($"{title} failed", FormatError(exception)).ShowDialog(this);
        }
        catch (Exception exception)
        {
            (Application.Current as App)?.LogCritical(title, exception);
            await RefreshAfterQuietErrorAsync(tab);
            await new ErrorDialog($"{title} failed", exception.Message).ShowDialog(this);
        }
        finally
        {
            if (version == _quietStatusVersion
                && DataContext is MainWindowViewModel currentViewModel
                && currentViewModel.StatusMessage == status)
            {
                currentViewModel.StatusMessage = string.Empty;
            }
        }
    }

    private static async Task RefreshAfterQuietErrorAsync(RepoTabViewModel tab)
    {
        try
        {
            await tab.RefreshStatusAsync();
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private async void OnFetchClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            var dialog = new FetchDialog(
                viewModel.FetchFromAllRemotes,
                viewModel.FetchPrune,
                viewModel.FetchAllTags,
                viewModel.FetchOverwriteTags);
            var result = await dialog.ShowDialog<FetchDialogResult?>(this);
            if (result is null)
            {
                return;
            }

            viewModel.FetchFromAllRemotes = result.FetchAllRemotes;
            viewModel.FetchPrune = result.Prune;
            viewModel.FetchAllTags = result.FetchAllTags;
            viewModel.FetchOverwriteTags = result.ForceTags;
            viewModel.PersistPreferences();
            var options = new FetchOptions(result.FetchAllRemotes, result.Prune, result.FetchAllTags, result.ForceTags);
            await ExecuteCommandAsync(tab, "Fetching", (output, token) => tab.FetchAsync(options, output, token));
        }, "Fetch");
    }

    private async void OnPullClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            var remotes = await tab.GetRemotesAsync();
            if (remotes.Count == 0)
            {
                await new ErrorDialog("Pull", "No remote repository configured.").ShowDialog(this);
                return;
            }

            var defaultRemote = remotes.Any(remote => remote.Name == viewModel.PullRemote)
                ? viewModel.PullRemote
                : remotes[0].Name;
            var branches = (await tab.GetCachedRemoteBranchNamesAsync(defaultRemote)).ToList();
            if (branches.Count == 0)
            {
                branches.Add(tab.BranchName);
            }

            var defaultBranch = branches.Contains(tab.BranchName, StringComparer.Ordinal) ? tab.BranchName : branches[0];
            var repositoryBehavior = viewModel.GetRepositorySettings(tab.RepoPath).PullBehavior;
            var rebase = viewModel.PullRebase
                || string.Equals(repositoryBehavior, "rebase", StringComparison.OrdinalIgnoreCase);
            var fastForwardOnly = !rebase
                && !string.Equals(repositoryBehavior, "merge", StringComparison.OrdinalIgnoreCase);

            var dialog = new PullDialog(
                remotes,
                branches,
                tab.BranchName,
                defaultRemote,
                defaultBranch,
                viewModel.PullCommitMerged,
                viewModel.PullIncludeMessages,
                viewModel.PullNoFastForward,
                rebase,
                fastForwardOnly,
                remote => tab.ListRemoteHeadsAsync(remote),
                behind: tab.HasBehind ? tab.Behind : null);
            var result = await dialog.ShowDialog<PullDialogResult?>(this);
            if (result is null)
            {
                return;
            }

            viewModel.PullRemote = result.Remote;
            viewModel.PullCommitMerged = result.CommitMerged;
            viewModel.PullIncludeMessages = result.IncludeMessages;
            viewModel.PullNoFastForward = result.NoFastForward;
            viewModel.PullRebase = result.Rebase;
            viewModel.PersistPreferences();
            var options = new PullOptions(
                result.Remote,
                result.RemoteBranch,
                result.CommitMerged,
                result.IncludeMessages,
                result.NoFastForward,
                result.Rebase,
                result.FastForwardOnly);
            var pullDetail = $"{result.Remote}/{result.RemoteBranch} → {tab.BranchName}";
            await ExecuteCommandAsync(tab, "Pulling", (output, token) => tab.PullAsync(options, output, token), pullDetail);
        }, "Pull");
    }

    private async void OnPushClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await ShowPushDialogAsync(viewModel, tab, tab.BranchName);
        }
    }

    private async Task ShowPushDialogAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        string localBranch,
        string? selectedRemote = null)
    {
        await RunUiAsync(async () =>
        {
            var remotes = await tab.GetRemotesAsync();
            if (remotes.Count == 0)
            {
                await new ErrorDialog("Push", "No remote repository configured.").ShowDialog(this);
                return;
            }

            var defaultRemote = string.IsNullOrWhiteSpace(selectedRemote)
                ? await tab.ResolveRemoteAsync(viewModel.PushRemote) ?? remotes[0].Name
                : remotes.Any(remote => remote.Name == selectedRemote)
                    ? selectedRemote
                    : remotes[0].Name;
            var defaultRemoteBranch = localBranch == tab.BranchName
                ? ResolveRemoteBranch(tab.Upstream, defaultRemote, localBranch)
                : localBranch;
            var dialog = new PushDialog(
                tab.Title,
                remotes,
                localBranch,
                defaultRemoteBranch,
                defaultRemote,
                viewModel.PushTrack,
                viewModel.PushAllTags,
                ahead: localBranch == tab.BranchName && tab.HasAhead ? tab.Ahead : null);
            var result = await dialog.ShowDialog<PushDialogResult?>(this);
            if (result is null)
            {
                return;
            }

            if (string.IsNullOrEmpty(result.Remote))
            {
                await new ErrorDialog("Push", "Choose a remote repository.").ShowDialog(this);
                return;
            }

            if (result.ForcePush)
            {
                var confirm = await new ConfirmDialog(
                    "Force push",
                    $"Force push '{result.LocalBranch}' to '{result.Remote}'?",
                    "Commits on the remote that you do not have locally are lost.",
                    "Force push",
                    dangerous: true).ShowDialog<bool>(this);
                if (!confirm)
                {
                    return;
                }
            }

            viewModel.PushRemote = result.Remote;
            viewModel.PushTrack = result.Track;
            viewModel.PushAllTags = result.PushAllTags;
            viewModel.PersistPreferences();
            var options = new PushOptions(
                result.Remote,
                result.LocalBranch,
                result.RemoteBranch,
                result.Track,
                result.PushAllTags,
                result.ForcePush);
            await ExecuteCommandAsync(tab, "Pushing", (output, token) => tab.PushAsync(options, output, token));
        }, "Push");
    }

    private static string ResolveRemoteBranch(string upstream, string remote, string localBranch)
    {
        if (!string.IsNullOrWhiteSpace(upstream))
        {
            if (upstream.StartsWith(remote + "/", StringComparison.Ordinal))
            {
                return upstream[(remote.Length + 1)..];
            }

            var slash = upstream.IndexOf('/');
            if (slash >= 0)
            {
                return upstream[(slash + 1)..];
            }
        }

        return localBranch;
    }

    private async void OnOperationAbortClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                var confirm = await new ConfirmDialog(
                    "Abort operation",
                    "Abort the merge?",
                    "Resolved conflicts and staged changes of this operation are lost.",
                    "Abort",
                    dangerous: true).ShowDialog<bool>(this);
                if (!confirm)
                {
                    return;
                }

                await ExecuteCommandAsync(tab, "Abort", (output, token) => tab.AbortOperationAsync(output, token));
            }
        }, "Abort operation");
    }

    private async void OnOperationContinueClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await ExecuteCommandAsync(tab, "Continue", (output, token) => tab.ContinueOperationAsync(output, token));
            }
        }, "Continue operation");
    }

    private async Task ResolveConflictAsync(ConflictFileItem item, string action)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            var allowConflictMarkers = false;
            if (action == "resolved")
            {
                bool hasConflictMarkers;
                try
                {
                    hasConflictMarkers = await tab.HasConflictMarkersAsync(item.Path);
                }
                catch (Exception exception)
                {
                    await new ErrorDialog("Resolve conflict", exception.Message).ShowDialog(this);
                    return;
                }

                if (hasConflictMarkers)
                {
                    var confirm = await new ConfirmDialog(
                        "Resolve conflict",
                        $"\"{item.Path}\" still contains conflict markers. Mark it resolved anyway?",
                        null,
                        "Resolve anyway",
                        dangerous: true).ShowDialog<bool>(this);
                    if (!confirm)
                    {
                        return;
                    }

                    allowConflictMarkers = true;
                }
            }

            await ExecuteCommandAsync(
                tab,
                "Resolve conflict",
                (output, token) => tab.ResolveConflictAsync(item.Path, action, allowConflictMarkers, output, token));
        }
    }

    private async void OnConflictOursClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is Button { DataContext: ConflictFileItem item })
            {
                await ResolveConflictAsync(item, "ours");
            }
        }, "Resolve conflict");
    }

    private async void OnConflictTheirsClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is Button { DataContext: ConflictFileItem item })
            {
                await ResolveConflictAsync(item, "theirs");
            }
        }, "Resolve conflict");
    }

    private async void OnConflictResolveClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is Button { DataContext: ConflictFileItem item })
            {
                await ResolveConflictAsync(item, "resolved");
            }
        }, "Resolve conflict");
    }

    private void OnConflictOpenEditorClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ConflictFileItem item }
            && DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab)
        {
            try
            {
                _platformShell.OpenInEditor(viewModel.EditorCommand, Path.Combine(tab.RepoPath, item.Path));
            }
            catch (Exception exception)
            {
                viewModel.StatusMessage = $"Failed to open editor: {exception.Message}";
            }
        }
    }

    private async void OnBranchContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not Button { DataContext: BranchItem branch } button
                || string.IsNullOrEmpty(branch.Name)
                || DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            e.Handled = true;
            await ShowBranchContextMenuAsync(button, branch, viewModel, tab, showAtPointer: true);
        }, "Branch actions");
    }

    private async Task ShowBranchContextMenuAsync(
        Control anchor,
        BranchItem branch,
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        IReadOnlyList<RefInfo> refs;
        try
        {
            refs = await tab.Session.ReadRefsAsync();
        }
        catch (GitException)
        {
            refs = [];
        }

        var remotes = await tab.GetRemotesAsync();
        var currentBranch = tab.BranchName;
        var hasUpstream = !string.IsNullOrWhiteSpace(branch.Upstream);
        var upstream = branch.Upstream ?? string.Empty;
        var remote = string.Empty;
        var remoteBranch = string.Empty;
        var hasRemoteParts = hasUpstream && TrySplitUpstream(upstream, out remote, out remoteBranch);
        var flyout = new MenuFlyout();

        void AddAction(
            string header,
            Func<Task> action,
            bool isEnabled = true,
            IBrush? foreground = null,
            KeyGesture? gesture = null)
        {
            var item = new MenuItem { Header = header, IsEnabled = isEnabled };
            if (foreground is not null)
            {
                item.Foreground = foreground;
            }

            if (gesture is not null)
            {
                item.InputGesture = gesture;
            }

            item.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(item);
        }

        void AddCommand(
            string header,
            Func<Action<string>, CancellationToken, Task<string?>> action,
            bool isEnabled = true,
            string? title = null,
            KeyGesture? gesture = null)
        {
            var item = new MenuItem { Header = header, IsEnabled = isEnabled };
            if (gesture is not null)
            {
                item.InputGesture = gesture;
            }

            item.Click += async (_, _) => await RunUiAsync(() => ExecuteCommandAsync(tab, title ?? header, action), title ?? header);
            flyout.Items.Add(item);
        }

        MenuItem AddSubmenu(string header, bool isEnabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = isEnabled };
            flyout.Items.Add(item);
            return item;
        }

        void AddChildAction(MenuItem parent, string header, Func<Task> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) => await RunUiAsync(action, header);
            parent.Items.Add(item);
        }

        void AddChildCommand(
            MenuItem parent,
            string header,
            Func<Action<string>, CancellationToken, Task<string?>> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) => await RunUiAsync(() => ExecuteCommandAsync(tab, header, action), header);
            parent.Items.Add(item);
        }

        flyout.Items.Add(new MenuItem
        {
            Header = new TextBlock
            {
                Text = branch.Name,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono"),
            },
            IsEnabled = false,
        });
        flyout.Items.Add(new Separator());

        AddCommand(
            "Checkout",
            (_, token) => viewModel.CheckoutBranchAsync(tab, branch.Name, token),
            isEnabled: !branch.IsCurrent);
        AddAction(
            $"Merge into {currentBranch}...",
            () => ConfirmAndMergeBranchAsync(tab, branch.Name),
            isEnabled: !branch.IsCurrent);
        AddAction(
            $"Rebase {currentBranch} onto this branch...",
            async () =>
            {
                var confirm = await new ConfirmDialog(
                    "Rebase",
                    $"Rebase {currentBranch} onto {branch.Name}?",
                    $"Local commits of {currentBranch} will be rewritten.",
                    "Rebase",
                    dangerous: false).ShowDialog<bool>(this);
                if (!confirm)
                {
                    return;
                }

                await ExecuteCommandAsync(
                    tab,
                    "Rebase",
                    (output, token) => tab.RebaseBranchAsync(branch.Name, output, token));
            },
            isEnabled: !branch.IsCurrent);
        flyout.Items.Add(new Separator());

        AddCommand(
            hasUpstream ? $"Pull {upstream}" : "Pull",
            (output, token) => tab.PullAsync(ResolvePullStrategy(viewModel, tab), output, token),
            isEnabled: branch.IsCurrent && hasUpstream,
            title: "Pull");
        AddCommand(
            hasUpstream ? $"Fast-forward to {upstream}" : "Fast-forward",
            (output, token) => hasRemoteParts
                ? tab.FastForwardBranchAsync(remote, remoteBranch, branch.Name, output, token)
                : Task.FromResult<string?>(null),
            isEnabled: !branch.IsCurrent && hasRemoteParts && branch.Behind > 0 && branch.Ahead == 0,
            title: "Fast-forward");
        AddCommand(
            hasUpstream ? $"Push to {upstream}" : "Push",
            (output, token) => hasRemoteParts
                ? tab.PushAsync(new PushOptions(remote, branch.Name, remoteBranch, Track: true), output, token)
                : Task.FromResult<string?>(null),
            isEnabled: hasRemoteParts,
            title: "Push");

        var pushToItem = AddSubmenu("Push to...", isEnabled: remotes.Count > 0);
        foreach (var remoteItem in remotes)
        {
            var selectedRemote = remoteItem.Name;
            AddChildAction(
                pushToItem,
                selectedRemote,
                () => ShowPushDialogAsync(viewModel, tab, branch.Name, selectedRemote));
        }

        if (remotes.Count == 0)
        {
            pushToItem.Items.Add(new MenuItem { Header = "No remotes", IsEnabled = false });
        }

        var trackItem = AddSubmenu("Track remote branch");
        foreach (var reference in refs
                     .Where(reference => reference.Kind == RefKind.RemoteBranch
                         && !reference.Name.EndsWith("/HEAD", StringComparison.Ordinal)
                         && string.Equals(GetShortRemoteBranchName(reference.Name), branch.Name, StringComparison.Ordinal))
                     .OrderBy(reference => reference.Name, StringComparer.OrdinalIgnoreCase))
        {
            var upstreamName = reference.Name;
            AddChildCommand(
                trackItem,
                upstreamName,
                (output, token) => tab.TrackBranchAsync(branch.Name, upstreamName, output, token));
        }

        AddChildAction(trackItem, "Other...", () => TrackBranchFromPromptAsync(tab, branch, remotes));
        if (hasUpstream)
        {
            trackItem.Items.Add(new Separator());
            AddChildCommand(
                trackItem,
                "Stop tracking",
                (output, token) => tab.UntrackBranchAsync(branch.Name, output, token));
        }

        flyout.Items.Add(new Separator());

        AddAction(
            $"Compare with {currentBranch}",
            () => ShowBranchDiffAsync(
                tab,
                tab.BranchName == "detached HEAD" ? "HEAD" : tab.BranchName,
                branch.Name,
                "Compare branches",
                "Compare branches"),
            isEnabled: !branch.IsCurrent);
        AddAction(
            "New branch from here...",
            () => OpenCreateBranchDialogAsync(viewModel, tab, branch.Name));
        AddAction(
            "New worktree...",
            () => OpenCreateWorktreeDialogAsync(viewModel, tab, null, branch.Name));
        flyout.Items.Add(new Separator());

        AddAction(
            "Create pull request...",
            () => CreatePullRequestAsync(viewModel, tab, branch, refs),
            isEnabled: hasUpstream);
        AddAction("Copy branch name", () => CopyTextAsync(branch.Name));
        flyout.Items.Add(new Separator());

        AddAction(
            "Rename...",
            () => RenameBranchWithPromptAsync(tab, branch),
            gesture: new KeyGesture(Key.F2));
        AddAction(
            "Delete...",
            () => DeleteBranchWithConfirmationAsync(tab, branch),
            isEnabled: !branch.IsCurrent,
            foreground: LookupBrush("WpDangerBrush"),
            gesture: new KeyGesture(Key.Delete));

        flyout.ShowAt(anchor, showAtPointer: showAtPointer);
    }

    private async Task RenameBranchWithPromptAsync(RepoTabViewModel tab, BranchItem branch)
    {
        var newName = await new TextPromptDialog("Rename branch", $"New name for '{branch.Name}':", branch.Name)
            .ShowDialog<string?>(this);
        if (string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        await ExecuteCommandAsync(
            tab,
            "Rename branch",
            (output, token) => tab.RenameBranchAsync(branch.Name, newName, output, token));
    }

    private async Task DeleteBranchWithConfirmationAsync(RepoTabViewModel tab, BranchItem branch)
    {
        if (branch.IsCurrent)
        {
            await new ErrorDialog("Delete", "Cannot delete the current branch.").ShowDialog(this);
            return;
        }

        var merged = await new WorktreeOps(tab.Session.Runner).IsBranchMergedAsync(tab.RepoPath, branch.Name, "HEAD");
        var confirm = await new ConfirmDialog(
            merged ? "Delete branch" : "Force delete branch",
            merged ? $"Delete branch \"{branch.Name}\"?" : $"Branch '{branch.Name}' is not fully merged. Delete it anyway?",
            null,
            merged ? "Delete branch" : "Force delete",
            dangerous: true).ShowDialog<bool>(this);
        if (!confirm)
        {
            return;
        }

        await ExecuteCommandAsync(tab, merged ? "Delete" : "Force delete", (output, token) =>
            tab.DeleteBranchAsync(branch.Name, !merged, output, token));
    }

    private async Task TrackBranchFromPromptAsync(
        RepoTabViewModel tab,
        BranchItem branch,
        IReadOnlyList<RemoteItem> remotes)
    {
        var initial = !string.IsNullOrWhiteSpace(branch.Upstream)
            ? branch.Upstream
            : remotes.Count > 0 ? $"{remotes[0].Name}/{branch.Name}" : branch.Name;
        var value = await new TextPromptDialog(
            "Track remote branch",
            "Remote branch (remote/name):",
            initial).ShowDialog<string?>(this);
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        value = value.Trim();
        if (!TrySplitUpstream(value, out _, out _))
        {
            await new ErrorDialog(
                "Track remote branch",
                "Enter a remote branch as remote/name.").ShowDialog(this);
            return;
        }

        await ExecuteCommandAsync(
            tab,
            "Track remote branch",
            (output, token) => tab.TrackBranchAsync(branch.Name, value, output, token));
    }

    private async Task CreatePullRequestAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        BranchItem branch,
        IReadOnlyList<RefInfo> refs)
    {
        if (!TrySplitUpstream(branch.Upstream ?? string.Empty, out var remote, out _))
        {
            await new ErrorDialog("Create pull request", "Branch has no upstream remote.").ShowDialog(this);
            return;
        }

        try
        {
            var remoteUrl = await new RemoteOps(tab.Session.Runner).ReadRemoteUrlAsync(tab.RepoPath, remote);
            var webUrl = RemoteOps.ToWebUrl(remoteUrl);
            if (string.IsNullOrEmpty(webUrl))
            {
                await new ErrorDialog("Create pull request", "No web remote URL found for this repository.").ShowDialog(this);
                return;
            }

            var baseBranch = ResolveBaseBranchName(viewModel, tab, refs);
            var url = RemoteOps.ToPullRequestUrl(webUrl, branch.Name, baseBranch);
            await RunShellActionAsync("Create pull request", () => _platformShell.OpenUrl(url));
        }
        catch (GitException exception)
        {
            await new ErrorDialog("Create pull request", FormatError(exception)).ShowDialog(this);
        }
    }

    private static PullStrategy ResolvePullStrategy(MainWindowViewModel viewModel, RepoTabViewModel tab)
    {
        var behavior = viewModel.GetRepositorySettings(tab.RepoPath).PullBehavior;
        if (string.Equals(behavior, "merge", StringComparison.OrdinalIgnoreCase))
        {
            return PullStrategy.Merge;
        }

        if (string.Equals(behavior, "rebase", StringComparison.OrdinalIgnoreCase))
        {
            return PullStrategy.Rebase;
        }

        return PullStrategy.FastForwardOnly;
    }

    private static string ResolveBaseBranchName(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        IReadOnlyList<RefInfo> refs)
    {
        var configured = viewModel.GetRepositoryBaseBranch(tab.RepoPath);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        var auto = new[] { "develop", "main", "master" }.FirstOrDefault(candidate =>
            refs.Any(reference => reference.Kind == RefKind.LocalBranch
                && string.Equals(reference.Name, candidate, StringComparison.Ordinal)));
        return auto ?? "main";
    }

    private static bool TrySplitUpstream(string upstream, out string remote, out string remoteBranch)
    {
        var slash = upstream.IndexOf('/');
        if (slash <= 0 || slash == upstream.Length - 1)
        {
            remote = string.Empty;
            remoteBranch = string.Empty;
            return false;
        }

        remote = upstream[..slash];
        remoteBranch = upstream[(slash + 1)..];
        return true;
    }

    private static string GetShortRemoteBranchName(string name)
    {
        var slash = name.IndexOf('/');
        return slash >= 0 && slash < name.Length - 1 ? name[(slash + 1)..] : name;
    }

    private static IBrush? LookupBrush(string key)
    {
        if (Application.Current is { } app
            && app.TryFindResource(key, app.ActualThemeVariant, out var value)
            && value is IBrush brush)
        {
            return brush;
        }

        return null;
    }

    private async void OnHistoryContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                || sender is not Control control)
            {
                return;
            }

            var commit = FindContextItem<HistoryRow>(e.Source, tab.SelectedCommit);
            if (commit is null)
            {
                return;
            }

            e.Handled = true;
            await ShowHistoryContextMenuAsync(control, commit, viewModel, tab, showAtPointer: true);
        }, "Commit actions");
    }

    private async Task ShowHistoryContextMenuAsync(
        Control control,
        HistoryRow commit,
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        RewriteEligibility? eligibility = null;
        try
        {
            eligibility = await tab.CheckRewriteEligibilityAsync(commit);
        }
        catch (GitException)
        {
        }

        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action, bool isEnabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = isEnabled };
            item.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(item);
        }

        MenuItem AddSubmenu(string header)
        {
            var item = new MenuItem { Header = header };
            flyout.Items.Add(item);
            return item;
        }

        void AddChildAction(MenuItem parent, string header, Func<Task> action, bool isEnabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = isEnabled };
            item.Click += async (_, _) => await RunUiAsync(action, header);
            parent.Items.Add(item);
        }

        AddAction("Copy SHA", () => CopyTextAsync(commit.Sha));
        AddAction("Create branch...", () => OpenCreateBranchDialogAsync(viewModel, tab));
        AddAction("Create tag...", () => OpenCreateTagDialogAsync(viewModel, tab, commit.Sha, commit.ShortSha, commit.Subject));
        AddAction("Create worktree...", () => OpenCreateWorktreeDialogAsync(viewModel, tab, commit.Sha, null));
        AddAction("Checkout detached", async () =>
        {
            var ok = await new ConfirmDialog(
                "Checkout detached",
                $"Switch to detached HEAD at {commit.ShortSha}?",
                null,
                "Checkout",
                dangerous: false).ShowDialog<bool>(this);
            if (!ok)
            {
                return;
            }

            await ExecuteCommandAsync(
                tab,
                "Checkout detached",
                (output, token) => tab.CheckoutDetachedAsync(commit.Sha, output, token));
        }, isEnabled: !commit.IsHead);
        AddAction("Cherry-pick", async () =>
        {
            var ok = await new ConfirmDialog(
                "Cherry-pick",
                $"Cherry-pick {commit.ShortSha} ({commit.Subject}) onto {tab.BranchName}?",
                null,
                "Cherry-pick",
                dangerous: false).ShowDialog<bool>(this);
            if (!ok)
            {
                return;
            }

            await ExecuteCommandAsync(tab, "Cherry-pick", (_, token) => tab.CherryPickAsync(commit.Sha, null, token));
        }, isEnabled: !commit.IsHead);
        AddAction("Revert", async () =>
        {
            var ok = await new ConfirmDialog(
                "Revert",
                $"Revert commit {commit.ShortSha} ({commit.Subject})?",
                null,
                "Revert",
                dangerous: false).ShowDialog<bool>(this);
            if (!ok)
            {
                return;
            }

            await ExecuteCommandAsync(tab, "Revert", (_, token) => tab.RevertAsync(commit.Sha, null, token));
        });
        AddAction("Reset soft", () => ConfirmAndResetAsync(tab, commit, ResetMode.Soft, "Changes stay staged."));
        AddAction("Reset mixed", () => ConfirmAndResetAsync(tab, commit, ResetMode.Mixed, "Changes stay in the working tree."));
        AddAction("Reset hard...", () => ConfirmAndResetAsync(tab, commit, ResetMode.Hard, "Changes are discarded."));
        if (eligibility is { CanRewrite: true })
        {
            var editHistory = AddSubmenu("Edit history");
            AddChildAction(editHistory, "Reword...", () => RewordCommitAsync(viewModel, tab, commit));
            AddChildAction(
                editHistory,
                "Fixup into previous",
                () => FixupCommitAsync(viewModel, tab, commit),
                isEnabled: !eligibility.IsRoot);
            AddChildAction(editHistory, "Drop...", () => DropCommitAsync(viewModel, tab, commit));
        }

        AddAction("Backups...", () => OpenHistoryEditsAsync(viewModel, tab));
        flyout.ShowAt(control, showAtPointer: showAtPointer);
    }

    private async Task ConfirmAndResetAsync(
        RepoTabViewModel tab,
        HistoryRow commit,
        ResetMode mode,
        string detail)
    {
        var label = mode switch
        {
            ResetMode.Soft => "Reset soft",
            ResetMode.Mixed => "Reset mixed",
            _ => "Reset hard",
        };
        var branchPushed = false;
        try
        {
            branchPushed = await new CommitOps(tab.Session.Runner).IsHeadOnRemoteAsync(tab.RepoPath);
        }
        catch (GitException)
        {
        }

        List<string>? lostFiles = null;
        string question;
        string detailText;
        if (mode == ResetMode.Hard)
        {
            question = $"Reset current branch and discard changes to {commit.ShortSha}?";
            try
            {
                var status = await tab.Session.ReadStatusAsync();
                lostFiles = status.Changes
                    .Where(change => change.Status != FileChangeStatus.Untracked)
                    .Select(change => change.Path)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
            }
            catch (GitException)
            {
            }

            detailText = lostFiles is { Count: > 0 }
                ? "Files that will be lost are listed below. A backup ref is created first."
                : "A backup ref is created first.";
        }
        else
        {
            question = $"Move {tab.BranchName} to {commit.ShortSha} ({commit.Subject})?";
            detailText = $"{detail} A backup ref is created first.";
        }

        if (branchPushed)
        {
            detailText += " The branch is already pushed. You will need a force push.";
        }

        var ok = await new ConfirmDialog(
            label,
            question,
            detailText,
            "Reset",
            mode == ResetMode.Hard,
            lostFiles is { Count: > 0 } ? lostFiles : null).ShowDialog<bool>(this);
        if (!ok)
        {
            return;
        }

        await ExecuteCommandAsync(
            tab,
            label,
            (output, token) => tab.ResetAsync(commit.Sha, mode, output, token));
    }

    private async void OnRemoteClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            try
            {
                var remoteUrl = await new Woodpile.Core.Ops.RemoteOps(tab.Session.Runner).ReadRemoteUrlAsync(tab.RepoPath);
                var webUrl = Woodpile.Core.Ops.RemoteOps.ToWebUrl(remoteUrl);
                if (string.IsNullOrEmpty(webUrl))
                {
                    await new ErrorDialog("Remote", "No web remote URL found for this repository.").ShowDialog(this);
                    return;
                }

                await RunShellActionAsync("Open remote", () => _platformShell.OpenUrl(webUrl));
            }
            catch (Woodpile.Core.Git.GitException exception)
            {
                await new ErrorDialog("Remote failed", exception.StandardError.Trim()).ShowDialog(this);
            }
        }, "Remote");
    }

    private async void OnCreateBranchClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await OpenCreateBranchDialogAsync(viewModel, tab);
            }
        }, "Create branch");
    }

    private void OnBranchPickerClick(object? sender, RoutedEventArgs e) => ShowBranchPicker(BranchButton);

    private void ShowBranchPicker(Button? button)
    {
        if (button is null
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        var entries = new List<BranchPickEntry>();
        foreach (var branch in tab.Branches)
        {
            if (branch.IsCurrent || string.IsNullOrEmpty(branch.Name))
            {
                continue;
            }

            var name = branch.Name;
            entries.Add(new BranchPickEntry(name, async () =>
                await ExecuteCommandAsync(tab, "Checkout", (_, token) => viewModel.CheckoutBranchAsync(tab, name, token))));
        }

        foreach (var remote in tab.RemoteBranches)
        {
            if (string.IsNullOrEmpty(remote.Sha))
            {
                continue;
            }

            var sha = remote.Sha;
            var name = string.IsNullOrEmpty(remote.Name) ? remote.Label.Trim() : remote.Name;
            entries.Add(new BranchPickEntry($"Remote: {name}", async () => await tab.SelectCommitByShaAsync(sha)));
        }

        entries.Add(new BranchPickEntry("New branch...", async () => await OpenCreateBranchDialogAsync(viewModel, tab)));
        entries.Add(new BranchPickEntry("New worktree...", async () => await OpenCreateWorktreeDialogAsync(viewModel, tab, null, null)));
        ShowPickerFlyout(button, entries, "Search branches...");
    }

    private async void OnMergeClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            var anchor = sender as Button ?? BranchButton;
            try
            {
                var refs = await tab.Session.ReadRefsAsync();
                var entries = new List<BranchPickEntry>();
                foreach (var reference in refs
                             .Where(reference => reference.Kind == RefKind.LocalBranch
                                 && !reference.IsCurrent
                                 && !string.Equals(reference.Name, tab.BranchName, StringComparison.Ordinal))
                             .OrderBy(reference => reference.Name, StringComparer.OrdinalIgnoreCase))
                {
                    var name = reference.Name;
                    entries.Add(new BranchPickEntry(name, () => ConfirmAndMergeBranchAsync(tab, name)));
                }

                foreach (var reference in refs
                             .Where(reference => reference.Kind == RefKind.RemoteBranch
                                 && !reference.Name.EndsWith("/HEAD", StringComparison.Ordinal))
                             .OrderBy(reference => reference.Name, StringComparer.OrdinalIgnoreCase))
                {
                    var name = reference.Name;
                    entries.Add(new BranchPickEntry($"Remote: {name}", () => ConfirmAndMergeBranchAsync(tab, name)));
                }

                if (entries.Count == 0)
                {
                    await new ErrorDialog("Merge", "No branches available to merge.").ShowDialog(this);
                    return;
                }

                ShowPickerFlyout(anchor, entries, "Search branches...");
            }
            catch (GitException exception)
            {
                await new ErrorDialog("Merge", FormatError(exception)).ShowDialog(this);
            }
        }, "Merge");
    }

    private async Task ConfirmAndMergeBranchAsync(RepoTabViewModel tab, string branchName)
    {
        var dialog = new MergeDialog(branchName, tab.BranchName);
        var result = await dialog.ShowDialog<MergeDialogResult?>(this);
        if (result is null)
        {
            return;
        }

        await ExecuteCommandAsync(
            tab,
            "Merging",
            (output, token) => tab.MergeBranchAsync(branchName, result.NoFastForward, output, token));
    }

    private void ShowPickerFlyout(Button? button, IReadOnlyList<BranchPickEntry> entries, string placeholder)
    {
        if (button is null)
        {
            return;
        }

        var searchBox = new TextBox
        {
            PlaceholderText = placeholder,
            Margin = new Thickness(0, 0, 0, 6),
        };
        var listBox = new ListBox { MaxHeight = 300, MinWidth = 320 };
        var flyout = new Flyout
        {
            Content = new StackPanel
            {
                Children = { searchBox, listBox },
            },
        };
        var visibleEntries = new List<BranchPickEntry>();

        void Refresh(string? filter)
        {
            var text = filter?.Trim() ?? string.Empty;
            visibleEntries = entries
                .Where(entry => text.Length == 0 || entry.Display.Contains(text, StringComparison.OrdinalIgnoreCase))
                .ToList();
            listBox.ItemsSource = visibleEntries.Select(entry => entry.Display).ToList();
            listBox.SelectedIndex = -1;
        }

        async Task ActivateAsync(BranchPickEntry entry)
        {
            flyout.Hide();
            await entry.Action();
        }

        async Task ActivateSelectedAsync()
        {
            if (visibleEntries.Count == 0)
            {
                return;
            }

            var index = listBox.SelectedIndex;
            if (index < 0 || index >= visibleEntries.Count)
            {
                index = 0;
            }

            await ActivateAsync(visibleEntries[index]);
        }

        searchBox.TextChanged += (_, _) => Refresh(searchBox.Text);
        listBox.Tapped += async (_, e) => await RunUiAsync(async () =>
        {
            if (e.Source is not Control { DataContext: string } || listBox.SelectedIndex < 0)
            {
                return;
            }

            await ActivateSelectedAsync();
        }, "Branch picker");
        async void OnPickerKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter)
            {
                return;
            }

            e.Handled = true;
            await RunUiAsync(ActivateSelectedAsync, "Branch picker");
        }

        searchBox.KeyDown += OnPickerKeyDown;
        listBox.KeyDown += OnPickerKeyDown;
        flyout.Opened += (_, _) => Dispatcher.UIThread.Post(() => searchBox.Focus());

        Refresh(string.Empty);
        flyout.ShowAt(button);
    }

    private sealed record BranchPickEntry(string Display, Func<Task> Action);

    private async Task OpenCreateBranchDialogAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        string? startBranch = null,
        string? startLabel = null)
    {
        var selected = startBranch is null ? tab.SelectedCommit : null;
        var existingBranches = await tab.GetLocalBranchNamesAsync();
        var branchOps = new BranchOps(tab.Session.Runner);
        var dialog = new BranchDialog(
            selected?.ShortSha,
            startBranch,
            startLabel,
            existingBranches,
            (name, token) => branchOps.IsValidNameAsync(tab.RepoPath, name, token));
        var result = await dialog.ShowDialog<BranchDialogResult?>(this);
        if (result is null || string.IsNullOrWhiteSpace(result.Name))
        {
            return;
        }

        var startPoint = result.UseSelectedCommit ? selected?.Sha : startBranch;
        await ExecuteCommandAsync(tab, "Create branch", (_, token) =>
            viewModel.CreateBranchAsync(tab, result.Name, result.Checkout, startPoint, token));
    }

    private async void OnCreateWorktreeClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
            {
                await OpenCreateWorktreeDialogAsync(viewModel, tab, null, null);
            }
        }, "Create worktree");
    }

    private async Task OpenCreateWorktreeDialogAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        string? selectedCommitSha,
        string? preselectedBranch)
    {
        var operations = new WorktreeOps(tab.Session.Runner);
        string mainPath;
        try
        {
            var worktrees = await operations.ListAsync(tab.RepoPath);
            mainPath = worktrees.FirstOrDefault(worktree => worktree.IsMain)?.Path ?? tab.RepoPath;
        }
        catch (GitException exception)
        {
            (Application.Current as App)?.LogCritical("Create worktree: list worktrees", exception);
            mainPath = tab.RepoPath;
        }

        var branches = await tab.GetLocalBranchNamesAsync();
        var currentBranch = tab.BranchName == "detached HEAD" ? null : tab.BranchName;
        var dialog = new WorktreeCreateDialog(
            mainPath,
            currentBranch,
            branches,
            selectedCommitSha,
            preselectedBranch,
            viewModel.WorktreePathTemplate,
            viewModel.WorktreeInitSubmodules,
            viewModel.WorktreeOpenInVsCode,
            viewModel.EditorCommand);
        var result = await dialog.ShowDialog<WorktreeCreateDialogResult?>(this);
        if (result is null)
        {
            return;
        }

        await CreateWorktreeAsync(viewModel, tab, operations, mainPath, result);
    }

    private async Task CreateWorktreeAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        WorktreeOps operations,
        string mainPath,
        WorktreeCreateDialogResult request)
    {
        var progress = tab.Progress;
        if (progress.IsRunning)
        {
            return;
        }

        var worktreePath = WorktreeOps.BuildWorktreePath(mainPath, request.BranchName, viewModel.WorktreePathTemplate);
        var created = false;
        var steps = new List<WorktreeStep>
        {
            new(
                "Updating .git/info/exclude",
                token => operations.EnsureExcludeAsync(tab.Session.CommonDir, token),
                Optional: false),
            new(
                $"Creating worktree at {worktreePath}",
                async token =>
                {
                    await tab.RunMutatingAsync(async queuedToken =>
                    {
                        await operations.AddAsync(
                            tab.RepoPath,
                            request.BranchName,
                            worktreePath,
                            request.BasePoint,
                            request.ExistingBranch,
                            text => progress.Append(text),
                            cancellationToken: queuedToken);
                        created = true;
                    }, token);
                },
                Optional: false),
        };

        if (request.InitializeSubmodules)
        {
            steps.Add(new WorktreeStep(
                "Initializing submodules",
                token => tab.RunMutatingAsync(async queuedToken =>
                {
                    await new SubmoduleOps(tab.Session.Runner)
                        .UpdateAsync(worktreePath, text => progress.Append(text), cancellationToken: queuedToken);
                }, token),
                Optional: true));
        }

        steps.Add(new WorktreeStep(
            "Writing worktree labels",
            async token =>
            {
                var metadata = new WorktreeMetadata
                {
                    Agent = request.Agent,
                    Task = request.Task,
                    CreatedAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                };
                await tab.RunMutatingAsync(async queuedToken =>
                {
                    await operations.WriteMetadataAsync(worktreePath, metadata, queuedToken);
                    if (!string.IsNullOrEmpty(request.Task))
                    {
                        await operations.SetBranchDescriptionAsync(worktreePath, request.BranchName, request.Task, queuedToken);
                    }
                }, token);
            },
            Optional: true));

        if (request.OpenInVsCode)
        {
            steps.Add(new WorktreeStep(
                PlatformText.OpeningInEditor(viewModel.EditorCommand),
                _ =>
                {
                    _platformShell.OpenInEditor(viewModel.EditorCommand, worktreePath);
                    return Task.CompletedTask;
                },
                Optional: true));
        }

        steps.Add(new WorktreeStep(
            "Opening worktree tab",
            async token =>
            {
                await viewModel.OpenWorktreeTabAsync(worktreePath);
                await tab.RefreshInfoAsync();
                tab.CancelHistoryLoad();
                App.FireAndForget(tab.LoadHistoryAsync(), "Load history");
            },
            Optional: true));

        progress.ShowOutput = viewModel.ShowFullOutput;
        progress.Begin("Creating worktree", request.BranchName);
        var token = progress.Cancellation.Token;
        var warnings = new List<string>();
        string? error = null;
        string? finalError = null;
        try
        {
            for (var i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                if (token.IsCancellationRequested)
                {
                    if (created)
                    {
                        warnings.Add("Cancelled: worktree was created, remaining steps were skipped.");
                    }
                    else
                    {
                        error = "Operation cancelled.";
                    }

                    break;
                }

                progress.SetStep(i + 1, steps.Count, step.Label);
                try
                {
                    await step.Execute(token);
                }
                catch (OperationCanceledException)
                {
                    if (created)
                    {
                        warnings.Add("Cancelled: worktree was created, remaining steps were skipped.");
                    }
                    else
                    {
                        error = "Operation cancelled.";
                    }

                    break;
                }
                catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    var message = FormatError(exception);
                    if (created && step.Optional)
                    {
                        warnings.Add($"{step.Label} failed: {message}");
                        progress.Append($"{message}\n");
                        continue;
                    }

                    error = message;
                    break;
                }
            }
        }
        catch (Exception exception)
        {
            (Application.Current as App)?.LogCritical("Create worktree", exception);
            error ??= exception.Message;
        }
        finally
        {
            finalError = error;
            if (finalError is null && warnings.Count > 0)
            {
                finalError = string.Join(Environment.NewLine, warnings);
            }

            progress.Complete(finalError);
            if (string.IsNullOrEmpty(finalError) && !progress.ShowOutput)
            {
                progress.Dismiss();
            }
        }

        if (!created)
        {
            return;
        }

        try
        {
            await tab.RefreshInfoAsync();
        }
        catch (GitException exception)
        {
            (Application.Current as App)?.LogCritical("Create worktree: refresh tab", exception);
        }

        if (finalError is null)
        {
            viewModel.StatusMessage = $"Worktree created: {worktreePath}";
        }
    }

    private static string FormatError(Exception exception) => UiErrorBoundary.FormatError(exception);

    private sealed record WorktreeStep(string Label, Func<CancellationToken, Task> Execute, bool Optional);

    private void OnShowChangesClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.IsChangesView = true;
        }
    }

    private void OnShowHistoryClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.IsChangesView = false;
        }
    }

    private void OnFindInHistoryClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.IsChangesView = false;
            tab.CloseFileHistory();
        }

        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void OnSwitchBranchClick(object? sender, RoutedEventArgs e) => ShowBranchPicker(BranchButton);

    private void OnAmendLastCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            tab.Amend = true;
        }
    }

    private async void OnChangeToggleStageClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab }
                && sender is CheckBox { DataContext: FileChangeItem item })
            {
                var selected = tab.SelectedChanges;
                if (selected.Count > 1 && selected.Contains(item))
                {
                    await ToggleStageFilesAsync(tab, selected);
                }
                else
                {
                    await ToggleStageFileAsync(tab, item);
                }
            }
        }, "Update staging");
    }

    private async void OnStageSelectedChangeClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            var items = GetSelectedChangeItems(tab);
            if (items.Count == 0 && tab.SelectedChange is { } item)
            {
                items.Add(item);
            }

            if (items.Count > 0)
            {
                await ToggleStageFilesAsync(tab, items);
            }
        }, "Update staging");
    }

    private async Task ToggleStageFileAsync(RepoTabViewModel tab, FileChangeItem item) =>
        await ToggleStageFilesAsync(tab, [item]);

    private async Task ToggleStageFilesAsync(RepoTabViewModel tab, IReadOnlyList<FileChangeItem> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        var paths = items.Select(item => item.Path).ToList();
        if (items[0].IsStaged)
        {
            var title = items.Count > 1 ? "Unstage files" : "Unstage file";
            await RunQuietAsync(tab, title, token => tab.UnstageFilesAsync(paths, cancellationToken: token));
        }
        else
        {
            var title = items.Count > 1 ? "Stage files" : "Stage file";
            await RunQuietAsync(tab, title, token => tab.StageFilesAsync(paths, cancellationToken: token));
        }
    }

    private void OnCommitFilesSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox list || DataContext is not MainWindowViewModel { ActiveTab: { } tab })
        {
            return;
        }

        var selected = new List<CommitFileItem>();
        if (list.SelectedItems is { } selectedItems)
        {
            var set = selectedItems.OfType<CommitFileItem>().ToHashSet();
            foreach (var item in tab.CommitFiles)
            {
                if (set.Contains(item))
                {
                    selected.Add(item);
                }
            }
        }

        tab.SetSelectedCommitFiles(selected);
    }

    private void OnChangesListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingChangeSelection
            || sender is not ListBox list
            || DataContext is not MainWindowViewModel { ActiveTab: { } tab }
            || tab.IsApplyingStatus)
        {
            return;
        }

        _syncingChangeSelection = true;
        try
        {
            var other = ReferenceEquals(list, StagedChangesList) ? UnstagedChangesList : StagedChangesList;
            if (list.SelectedItems is { Count: > 0 })
            {
                other.UnselectAll();
            }

            var selected = new List<FileChangeItem>();
            if (list.SelectedItems is { } selectedItems)
            {
                var set = selectedItems.OfType<FileChangeItem>().ToHashSet();
                foreach (var item in list.Items.OfType<FileChangeItem>())
                {
                    if (set.Contains(item))
                    {
                        selected.Add(item);
                    }
                }
            }

            tab.SelectedChangeCount = selected.Count;
            tab.SelectedChangesAllUntracked = selected.Count > 0 && selected.All(item => item.Status == '?');
            var added = e.AddedItems.OfType<FileChangeItem>().LastOrDefault();
            var primary = tab.SelectedChange;
            if (added is not null)
            {
                primary = added;
            }
            else if (selected.Count == 0)
            {
                primary = null;
            }
            else if (primary is null || !selected.Contains(primary))
            {
                primary = selected[^1];
            }

            tab.SetSelectedChanges(selected, primary);
        }
        finally
        {
            _syncingChangeSelection = false;
        }
    }

    private async void OnCommitFilesKeyDown(object? sender, KeyEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not ListBox list || DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            if (!e.KeyModifiers.HasFlag(PlatformModifier)
                || e.KeyModifiers.HasFlag(KeyModifiers.Shift)
                || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            {
                return;
            }

            if (e.Key == Key.A)
            {
                e.Handled = true;
                list.SelectAll();
                return;
            }

            if (e.Key == Key.C)
            {
                var paths = tab.SelectedCommitFiles.Select(file => file.Path).ToList();
                if (paths.Count > 0)
                {
                    e.Handled = true;
                    await CopyTextAsync(string.Join(Environment.NewLine, paths));
                }
            }
        }, "Commit files");
    }

    private async void OnChangesListKeyDown(object? sender, KeyEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            if (e.KeyModifiers.HasFlag(PlatformModifier)
                && !e.KeyModifiers.HasFlag(KeyModifiers.Shift)
                && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            {
                if (e.Key == Key.A && sender is ListBox list)
                {
                    e.Handled = true;
                    list.SelectAll();
                    return;
                }

                if (e.Key == Key.C)
                {
                    var paths = tab.SelectedChanges.Select(item => item.Path).ToList();
                    if (paths.Count > 0)
                    {
                        e.Handled = true;
                        await CopyTextAsync(string.Join(Environment.NewLine, paths));
                    }
                }

                return;
            }

            if (e.KeyModifiers != KeyModifiers.None)
            {
                return;
            }

            if (e.Key == Key.Delete)
            {
                var selected = GetSelectedChangeItems(tab);
                if (selected.Count == 0 && GetFocusedChangeItem() is { } focusedDeleteItem)
                {
                    selected.Add(focusedDeleteItem);
                }

                if (selected.Count == 0)
                {
                    return;
                }

                e.Handled = true;
                await DiscardSelectedChangeAsync(tab, selected);
                return;
            }

            if (e.Key != Key.Space)
            {
                return;
            }

            var items = GetSelectedChangeItems(tab);
            if (items.Count == 0 && GetFocusedChangeItem() is { } focusedItem)
            {
                items.Add(focusedItem);
            }

            if (items.Count == 0)
            {
                return;
            }

            e.Handled = true;
            var sourceList = sender as ListBox;
            await ToggleStageFilesAsync(tab, items);
            if (sourceList is not null)
            {
                DispatcherTimer.RunOnce(
                    () =>
                    {
                        if (DataContext is not MainWindowViewModel viewModel || !ReferenceEquals(viewModel.ActiveTab, tab))
                        {
                            return;
                        }

                        if ((sourceList.IsEffectivelyVisible && FocusFirstChangeItem(sourceList))
                            || !CommitMessageBox.IsEffectivelyVisible)
                        {
                            return;
                        }

                        CommitMessageBox.Focus(NavigationMethod.Tab);
                    },
                    TimeSpan.FromMilliseconds(100));
            }
        }, "Changes");
    }

    private void FocusChangesList()
    {
        if (!FocusFirstChangeItem(UnstagedChangesList) && !FocusFirstChangeItem(StagedChangesList))
        {
            CommitMessageBox.Focus(NavigationMethod.Tab);
        }
    }

    private static bool FocusFirstChangeItem(ListBox list)
    {
        if (list.ItemCount == 0 || !list.IsEffectivelyVisible)
        {
            return false;
        }

        list.SelectedIndex = 0;
        var container = list.GetVisualDescendants().OfType<ListBoxItem>().FirstOrDefault();
        container?.Focus(NavigationMethod.Tab);
        return container is not null;
    }

    private FileChangeItem? GetFocusedChangeItem()
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        for (Visual? visual = focused; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is ListBoxItem { DataContext: FileChangeItem item })
            {
                return item;
            }
        }

        return null;
    }

    private List<FileChangeItem> GetSelectedChangeItems(RepoTabViewModel tab)
    {
        var items = new List<FileChangeItem>();
        if (DataContext is not MainWindowViewModel viewModel || !ReferenceEquals(viewModel.ActiveTab, tab))
        {
            return items;
        }

        Collect(StagedChangesList, items);
        Collect(UnstagedChangesList, items);
        return items;

        static void Collect(ListBox list, List<FileChangeItem> target)
        {
            if (list.SelectedItems is not { } selected)
            {
                return;
            }

            foreach (var item in selected)
            {
                if (item is FileChangeItem change)
                {
                    target.Add(change);
                }
            }
        }
    }

    private async void OnStageHunkRequested(object? sender, HunkItem hunk)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await RunQuietAsync(tab, "Apply hunk", token => tab.ApplyHunkAsync(hunk.Index, cancellationToken: token));
            }
        }, "Apply hunk");
    }

    private async void OnApplySelectedLinesClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await RunQuietAsync(tab, "Apply selected lines", token => tab.ApplySelectedLinesAsync(cancellationToken: token));
            }
        }, "Apply selected lines");
    }

    private async void OnDiscardChangeClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            var items = GetSelectedChangeItems(tab);
            if (items.Count == 0 && tab.SelectedChange is { } single)
            {
                items.Add(single);
            }

            if (items.Count > 0)
            {
                await DiscardSelectedChangeAsync(tab, items);
            }
        }, "Discard");
    }

    private async Task DiscardSelectedChangeAsync(RepoTabViewModel tab, IReadOnlyList<FileChangeItem> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        if (items.Any(item => item.IsStaged))
        {
            await new ErrorDialog("Discard", "Unstage staged files before discarding them.").ShowDialog(this);
            return;
        }

        var untrackedFileCount = 0;
        foreach (var item in items.Where(item => item.Status == '?'))
        {
            if (item.Path.EndsWith('/') || item.Path.EndsWith('\\'))
            {
                try
                {
                    untrackedFileCount += (await tab.Session.ReadUntrackedFilesAsync(item.Path)).Count;
                }
                catch (GitException)
                {
                    untrackedFileCount++;
                }
            }
            else
            {
                untrackedFileCount++;
            }
        }

        var allUntracked = items.All(item => item.Status == '?');
        var trashName = PlatformShell.TrashName;
        string title;
        string question;
        string detailText;
        string confirmText;
        bool dangerous;
        IReadOnlyList<string>? listedItems = null;
        if (allUntracked)
        {
            title = untrackedFileCount == 1 ? "Delete file" : "Delete files";
            question = untrackedFileCount == 1
                ? $"Delete '{items[0].Path}'?"
                : $"Delete {untrackedFileCount} files?";
            detailText = $"Files are moved to the {trashName}.";
            confirmText = $"Move to {trashName}";
            dangerous = false;
            if (untrackedFileCount != 1)
            {
                listedItems = items.Select(item => item.Path).ToList();
            }
        }
        else
        {
            title = "Discard changes";
            var discardCount = items.Count(item => item.Status != '?');
            var keepNote = untrackedFileCount > 0
                ? (untrackedFileCount == 1 ? "1 untracked file is kept." : $"{untrackedFileCount} untracked files are kept.")
                : string.Empty;
            question = items.Count == 1 && untrackedFileCount == 0
                ? $"Discard changes to '{items[0].Path}'?"
                : $"Discard changes to {discardCount} changed {(discardCount == 1 ? "file" : "files")}?";
            var lossNote = items.Count == 1 && untrackedFileCount == 0
                ? "Your edits in this file will be lost. This cannot be undone."
                : "Your edits in these files will be lost. This cannot be undone.";
            detailText = keepNote.Length > 0 ? $"{keepNote} {lossNote}" : lossNote;
            confirmText = "Discard";
            dangerous = true;
            if (discardCount > 1)
            {
                listedItems = items.Where(item => item.Status != '?').Select(item => item.Path).ToList();
            }
        }

        var confirm = await new ConfirmDialog(
            title,
            question,
            detailText,
            confirmText,
            dangerous,
            listedItems).ShowDialog<bool>(this);
        if (confirm)
        {
            await RunQuietAsync(tab, "Discard", token => tab.DiscardChangesAsync(items, cancellationToken: token));
        }
    }

    private async void OnDiscardToolbarClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            if (tab.IsChangesView)
            {
                var selectedItems = GetSelectedChangeItems(tab);
                if (selectedItems.Count == 0 && tab.SelectedChange is { } selected)
                {
                    selectedItems.Add(selected);
                }

                if (selectedItems.Count > 0)
                {
                    await DiscardSelectedChangeAsync(tab, selectedItems);
                    return;
                }
            }

            if (tab.ChangesCount <= 0)
            {
                return;
            }

            var confirm = await new ConfirmDialog(
                "Discard all changes",
                "Discard ALL changes in the working copy?",
                $"{tab.ChangesSummary}. Untracked files are kept. This cannot be undone.",
                "Discard all",
                dangerous: true).ShowDialog<bool>(this);
            if (confirm)
            {
                await ExecuteCommandAsync(tab, "Discard all", (output, token) => tab.DiscardAllChangesAsync(output, token));
            }
        }, "Discard");
    }

    private async void OnDiscardHunkRequested(object? sender, HunkItem hunk)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            var confirm = await new ConfirmDialog(
                "Discard hunk",
                $"Discard changes in hunk {hunk.Index + 1}?",
                "Your edits in this hunk will be lost. This cannot be undone.",
                "Discard",
                dangerous: true).ShowDialog<bool>(this);
            if (confirm)
            {
                await RunQuietAsync(tab, "Discard hunk", token => tab.DiscardHunkAsync(hunk.Index, cancellationToken: token));
            }
        }, "Discard hunk");
    }

    private async void OnCommitClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab } && tab.CanCommit)
            {
                await ExecuteCommandAsync(tab, "Committing", (output, token) => tab.CommitAsync(output, token));
            }
        }, "Commit");
    }

    private void OnCommitMessageKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(PlatformModifier))
        {
            e.Handled = true;
            OnCommitClick(sender, e);
        }
    }

    private async void OnUpdateSubmodulesClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await ExecuteCommandAsync(tab, "Updating submodules", (output, token) => tab.UpdateSubmodulesAsync(output, token));
            }
        }, "Update submodules");
    }

    private async void OnStageAllClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await RunQuietAsync(tab, "Stage all", token => tab.StageAllAsync(cancellationToken: token));
            }
        }, "Stage all");
    }

    private async void OnUnstageAllClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab })
            {
                await RunQuietAsync(tab, "Unstage all", token => tab.UnstageAllAsync(cancellationToken: token));
            }
        }, "Unstage all");
    }

    private async void OnParentClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } tab }
                && sender is Button { DataContext: SidebarRefItem item }
                && !string.IsNullOrEmpty(item.Sha))
            {
                await tab.SelectCommitByShaAsync(item.Sha);
            }
        }, "Open commit");
    }

    private void OnBranchGroupTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: BranchItem { IsGroup: true } branch }
            && DataContext is MainWindowViewModel { ActiveTab: { } tab })
        {
            e.Handled = true;
            tab.ToggleBranchGroup(branch.FullPath);
        }
    }

    private void OnSidebarRefTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Control { DataContext: SidebarRefItem item })
        {
            return;
        }

        if (item.IsGroup)
        {
            if (DataContext is MainWindowViewModel { ActiveTab: { } groupTab })
            {
                e.Handled = true;
                if (IsWithin(sender as Control, RemoteBranchesList))
                {
                    groupTab.ToggleRemoteGroup(item.FullPath);
                }
                else if (IsWithin(sender as Control, TagsList))
                {
                    groupTab.ToggleTagGroup(item.FullPath);
                }
            }

            return;
        }

        App.FireAndForget(OpenSidebarRefAsync(sender as Control, item), "Open commit");
    }

    private async Task OpenSidebarRefAsync(Control? control, SidebarRefItem item)
    {
        await RunUiAsync(async () =>
        {
            if (string.IsNullOrEmpty(item.Sha)
                || DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            if (control is not null && FindVisualAncestor<ListBoxItem>(control) is { } listItem)
            {
                SelectAndFocusListRow(listItem, NavigationMethod.Pointer);
            }

            await tab.SelectCommitByShaAsync(item.Sha);
        }, "Open commit");
    }

    private static bool IsSidebarGroupItem(object? dataContext) =>
        dataContext is BranchItem { IsGroup: true } or SidebarRefItem { IsGroup: true };

    private void ToggleSidebarGroup(RepoTabViewModel tab, ListBox list, object? dataContext)
    {
        if (dataContext is BranchItem { IsGroup: true } branch)
        {
            tab.ToggleBranchGroup(branch.FullPath);
        }
        else if (dataContext is SidebarRefItem { IsGroup: true } item)
        {
            if (ReferenceEquals(list, RemoteBranchesList))
            {
                tab.ToggleRemoteGroup(item.FullPath);
            }
            else if (ReferenceEquals(list, TagsList))
            {
                tab.ToggleTagGroup(item.FullPath);
            }
        }
    }

    private void HandleSidebarExpandKey(RepoTabViewModel tab, ListBox list, ListBoxItem row, Key key)
    {
        var data = row.DataContext;
        var isGroup = IsSidebarGroupItem(data);
        var isExpanded = data switch
        {
            BranchItem branch => branch.IsExpanded,
            SidebarRefItem item => item.IsExpanded,
            _ => true,
        };

        if (key == Key.Right)
        {
            if (isGroup && !isExpanded)
            {
                ToggleSidebarGroup(tab, list, data);
            }

            return;
        }

        if (isGroup && isExpanded)
        {
            ToggleSidebarGroup(tab, list, data);
            return;
        }

        FocusParentSidebarGroup(list, row);
    }

    private static void FocusParentSidebarGroup(ListBox list, ListBoxItem row)
    {
        var parentPath = row.DataContext switch
        {
            BranchItem { IsGroup: true } branch => GetParentGroupPath(branch.FullPath),
            BranchItem branch => GetParentGroupPathFromName(branch.Name),
            SidebarRefItem { IsGroup: true } item => GetParentGroupPath(item.FullPath),
            SidebarRefItem item => GetParentGroupPathFromName(item.Name),
            _ => null,
        };
        if (parentPath is null)
        {
            return;
        }

        foreach (var candidate in list.Items)
        {
            var isParent = candidate switch
            {
                BranchItem { IsGroup: true } group => string.Equals(group.FullPath, parentPath, StringComparison.Ordinal),
                SidebarRefItem { IsGroup: true } group => string.Equals(group.FullPath, parentPath, StringComparison.Ordinal),
                _ => false,
            };
            if (isParent && candidate is not null && list.ContainerFromItem(candidate) is ListBoxItem container)
            {
                SelectAndFocusListRow(container, NavigationMethod.Directional);
                container.BringIntoView();
                return;
            }
        }
    }

    private static string? GetParentGroupPath(string fullPath)
    {
        var trimmed = fullPath.TrimEnd('/');
        var slash = trimmed.LastIndexOf('/');
        return slash > 0 ? trimmed[..(slash + 1)] : null;
    }

    private static string? GetParentGroupPathFromName(string name)
    {
        var slash = name.LastIndexOf('/');
        return slash > 0 ? name[..(slash + 1)] : null;
    }

    private async void OnCreateTagClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            var selected = sender is Button ? null : tab.SelectedCommit;
            if (selected is not null)
            {
                await OpenCreateTagDialogAsync(viewModel, tab, selected.Sha, selected.ShortSha, selected.Subject);
                return;
            }

            try
            {
                var head = await tab.Session.ReadHeadAsync();
                if (string.IsNullOrEmpty(head.Sha))
                {
                    await new ErrorDialog("New tag", "Repository has no commits.").ShowDialog(this);
                    return;
                }

                var body = await tab.Session.ReadBodyAsync(head.Sha);
                var subject = body.Split('\n')[0].TrimEnd('\r');
                var shortSha = head.Sha.Length > 7 ? head.Sha[..7] : head.Sha;
                await OpenCreateTagDialogAsync(viewModel, tab, head.Sha, shortSha, subject);
            }
            catch (GitException exception)
            {
                await new ErrorDialog("New tag", FormatError(exception)).ShowDialog(this);
            }
        }, "New tag");
    }

    private async Task OpenCreateTagDialogAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        string sha,
        string shortSha,
        string subject)
    {
        var remote = await tab.ResolveRemoteAsync(viewModel.PushRemote);
        var existingTags = await tab.GetTagNamesAsync();
        var tagOps = new TagOps(tab.Session.Runner);
        var dialog = new NewTagDialog(
            shortSha,
            subject,
            remote,
            existingTags,
            (name, token) => tagOps.IsValidNameAsync(tab.RepoPath, name, token));
        var result = await dialog.ShowDialog<NewTagDialogResult?>(this);
        if (result is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(result.Name))
        {
            await new ErrorDialog("New tag", "Tag name is required.").ShowDialog(this);
            return;
        }

        await ExecuteCommandAsync(
            tab,
            "Create tag",
            (output, token) => tab.CreateTagAsync(
                result.Name,
                sha,
                result.Message,
                remote ?? string.Empty,
                result.PushToRemote,
                output,
                token));
    }

    private async void OnTagContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not Control { DataContext: SidebarRefItem item } control
                || DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                || string.IsNullOrEmpty(item.Name))
            {
                return;
            }

            e.Handled = true;
            await ShowTagContextMenuAsync(control, item, viewModel, tab, showAtPointer: true);
        }, "Tag actions");
    }

    private async Task ShowTagContextMenuAsync(
        Control anchor,
        SidebarRefItem item,
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        var tagName = item.Name;
        var remote = await tab.ResolveRemoteAsync(viewModel.PushRemote);
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action, bool isEnabled = true)
        {
            var menuItem = new MenuItem { Header = header, IsEnabled = isEnabled };
            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        flyout.Items.Add(new MenuItem
        {
            Header = new TextBlock
            {
                Text = tagName,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono"),
            },
            IsEnabled = false,
        });
        flyout.Items.Add(new Separator());
        AddAction("Checkout (detached HEAD)", () => CheckoutTagDetachedAsync(tab, tagName, item.Sha));
        AddAction(
            "New branch from tag...",
            () => OpenCreateBranchDialogAsync(viewModel, tab, item.Sha, $"From tag: {tagName}"));
        AddAction(
            remote is null ? "Push tag" : $"Push to {remote}",
            async () =>
            {
                if (remote is null)
                {
                    return;
                }

                await ExecuteCommandAsync(
                    tab,
                    "Push tag",
                    (output, token) => tab.PushTagAsync(tagName, remote, output, token));
            },
            isEnabled: remote is not null);
        AddAction("Copy name", () => CopyTextAsync(tagName));
        AddAction("Delete...", () => DeleteTagWithDialogAsync(tab, tagName, remote));
        flyout.ShowAt(anchor, showAtPointer: showAtPointer);
    }

    private async Task CheckoutTagDetachedAsync(RepoTabViewModel tab, string tagName, string sha)
    {
        var ok = await new ConfirmDialog(
            "Checkout detached",
            $"Switch to detached HEAD at {tagName}?",
            null,
            "Checkout",
            dangerous: false).ShowDialog<bool>(this);
        if (!ok)
        {
            return;
        }

        await ExecuteCommandAsync(
            tab,
            "Checkout detached",
            (output, token) => tab.CheckoutDetachedAsync(sha, output, token));
    }

    private async Task DeleteTagWithDialogAsync(
        MainWindowViewModel viewModel,
        RepoTabViewModel tab,
        string tagName)
    {
        var remote = await tab.ResolveRemoteAsync(viewModel.PushRemote);
        await DeleteTagWithDialogAsync(tab, tagName, remote);
    }

    private async Task DeleteTagWithDialogAsync(RepoTabViewModel tab, string tagName, string? remote)
    {
        var result = await new DeleteTagDialog(tagName, remote).ShowDialog<DeleteTagDialogResult?>(this);
        if (result is null)
        {
            return;
        }

        await ExecuteCommandAsync(
            tab,
            "Delete tag",
            (output, token) => tab.DeleteTagAsync(
                tagName,
                result.DeleteOnRemote,
                remote ?? string.Empty,
                output,
                token));
    }

    private async void OnRemoteBranchContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not Control { DataContext: SidebarRefItem item } control
                || DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                || string.IsNullOrEmpty(item.Name))
            {
                return;
            }

            e.Handled = true;
            await ShowRemoteBranchContextMenuAsync(control, item, tab, showAtPointer: true);
        }, "Remote branch actions");
    }

    private async Task ShowRemoteBranchContextMenuAsync(
        Control anchor,
        SidebarRefItem item,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        var remoteBranchName = item.Name;
        var currentBranch = tab.BranchName == "detached HEAD" ? "HEAD" : tab.BranchName;
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action, bool isEnabled = true, IBrush? foreground = null)
        {
            var menuItem = new MenuItem { Header = header, IsEnabled = isEnabled };
            if (foreground is not null)
            {
                menuItem.Foreground = foreground;
            }

            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        AddAction("Checkout as local branch...", () => CheckoutRemoteBranchWithDialogAsync(tab, remoteBranchName));
        AddAction(
            $"Merge into {currentBranch}...",
            () => ConfirmAndMergeBranchAsync(tab, remoteBranchName));
        AddAction(
            $"Compare with {currentBranch}",
            () => ShowBranchDiffAsync(
                tab,
                currentBranch,
                remoteBranchName,
                "Compare branches",
                "Compare branches"));
        AddAction("Copy name", () => CopyTextAsync(remoteBranchName));
        AddAction(
            "Delete remote branch...",
            () => DeleteRemoteBranchWithConfirmationAsync(tab, remoteBranchName),
            foreground: LookupBrush("WpDangerBrush"));
        flyout.ShowAt(anchor, showAtPointer: showAtPointer);
    }

    private async void OnRemoteBranchDoubleTapped(object? sender, TappedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not Control { DataContext: SidebarRefItem { IsGroup: false } item }
                || string.IsNullOrEmpty(item.Name)
                || DataContext is not MainWindowViewModel { ActiveTab: { } tab })
            {
                return;
            }

            e.Handled = true;
            await CheckoutRemoteBranchWithDialogAsync(tab, item.Name);
        }, "Checkout remote branch");
    }

    private async Task CheckoutRemoteBranchWithDialogAsync(RepoTabViewModel tab, string remoteBranchName)
    {
        var localBranches = await tab.GetLocalBranchNamesAsync();
        var branchOps = new BranchOps(tab.Session.Runner);
        var result = await new CheckoutRemoteDialog(
            remoteBranchName,
            GetShortRemoteBranchName(remoteBranchName),
            localBranches,
            (name, token) => branchOps.IsValidNameAsync(tab.RepoPath, name, token))
            .ShowDialog<CheckoutRemoteDialogResult?>(this);
        if (result is null || string.IsNullOrWhiteSpace(result.LocalBranchName))
        {
            return;
        }

        if (result.CheckoutExisting && DataContext is MainWindowViewModel viewModel)
        {
            await ExecuteCommandAsync(
                tab,
                "Checkout remote branch",
                (_, token) => viewModel.CheckoutBranchAsync(tab, result.LocalBranchName, token));
            return;
        }

        await ExecuteCommandAsync(
            tab,
            "Checkout remote branch",
            (output, token) => tab.CheckoutRemoteAsLocalAsync(
                result.LocalBranchName,
                remoteBranchName,
                output,
                result.Track,
                token));
    }

    private async Task DeleteRemoteBranchWithConfirmationAsync(RepoTabViewModel tab, string remoteBranchName)
    {
        if (!TrySplitUpstream(remoteBranchName, out var remote, out var shortName))
        {
            return;
        }

        var confirm = await new ConfirmDialog(
            "Delete remote branch",
            $"Delete remote branch \"{remoteBranchName}\" from remote \"{remote}\"?",
            null,
            "Delete remote branch",
            dangerous: true).ShowDialog<bool>(this);
        if (!confirm)
        {
            return;
        }

        await ExecuteCommandAsync(
            tab,
            "Delete remote branch",
            (output, token) => tab.DeleteRemoteBranchAsync(remote, shortName, output, token));
    }

    private async void OnStashClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel || viewModel.ActiveTab is not { } tab)
            {
                return;
            }

            if (sender is Button { DataContext: StashEntry entry })
            {
                await ShowStashDiffAsync(tab, entry);
                return;
            }

            var dialog = new StashDialog();
            var result = await dialog.ShowDialog<StashDialogResult?>(this);
            if (result is null)
            {
                return;
            }

            await ExecuteCommandAsync(
                tab,
                "Stashing",
                (output, token) => tab.CreateStashAsync(result.Message, result.IncludeUntracked, output, token));
        }, "Stash");
    }

    private async Task ShowStashDiffAsync(RepoTabViewModel tab, StashEntry entry)
    {
        try
        {
            var files = await new StashOps(tab.Session.Runner).ReadDiffAsync(tab.RepoPath, entry.RefName);
            var lines = new List<DiffLine>();
            foreach (var file in files)
            {
                if (file.IsBinary)
                {
                    lines.Add(new DiffLine(DiffLineKind.Context, null, null, $"{file.NewPath} (binary file)"));
                    continue;
                }

                foreach (var hunk in file.Hunks)
                {
                    lines.AddRange(hunk.Lines);
                }
            }

            if (lines.Count == 0)
            {
                lines.Add(new DiffLine(DiffLineKind.Context, null, null, "No changes."));
            }

            await new DiffPreviewDialog("Stash diff", entry.Display, lines).ShowDialog(this);
        }
        catch (GitException exception)
        {
            await new ErrorDialog("Stash diff", FormatError(exception)).ShowDialog(this);
        }
    }

    private void OnStashContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { DataContext: StashEntry entry } button
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        e.Handled = true;
        ShowStashContextMenu(button, entry, tab, showAtPointer: true);
    }

    private void ShowStashContextMenu(
        Button button,
        StashEntry entry,
        RepoTabViewModel tab,
        bool showAtPointer)
    {
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(item);
        }

        void AddCommand(string header, Func<Action<string>, CancellationToken, Task<string?>> action)
        {
            var item = new MenuItem { Header = header };
            item.Click += async (_, _) => await RunUiAsync(() => ExecuteCommandAsync(tab, header, action), header);
            flyout.Items.Add(item);
        }

        AddAction("Show changes", () => ShowStashDiffAsync(tab, entry));
        AddCommand("Apply", (output, token) => tab.ApplyStashAsync(entry.RefName, output, entry.Sha, cancellationToken: token));
        AddCommand("Pop", (output, token) => tab.PopStashAsync(entry.RefName, output, entry.Sha, cancellationToken: token));
        AddAction("Drop...", async () =>
        {
            var confirm = await new ConfirmDialog(
                "Drop stash",
                $"Drop {entry.RefName}: {entry.Message}?",
                "This cannot be undone.",
                "Drop stash",
                dangerous: true).ShowDialog<bool>(this);
            if (confirm)
            {
                await ExecuteCommandAsync(tab, "Drop stash", (output, token) => tab.DropStashAsync(entry.RefName, output, entry.Sha, cancellationToken: token));
            }
        });
        flyout.ShowAt(button, showAtPointer: showAtPointer);
    }

    private async void OnSubmoduleDoubleTapped(object? sender, TappedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                || sender is not Button { DataContext: SubmoduleItem item })
            {
                return;
            }

            e.Handled = true;
            await OpenSubmoduleAsync(viewModel, tab, item);
        }, "Submodule");
    }

    private void OnSubmoduleContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Button { DataContext: SubmoduleItem item } button
            || DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab)
        {
            return;
        }

        e.Handled = true;
        var flyout = new MenuFlyout();
        void AddAction(string header, Func<Task> action)
        {
            var menuItem = new MenuItem { Header = header };
            menuItem.Click += async (_, _) => await RunUiAsync(action, header);
            flyout.Items.Add(menuItem);
        }

        var fullPath = GetSubmoduleFullPath(tab, item);
        AddAction("Open", () => OpenSubmoduleAsync(viewModel, tab, item));
        AddAction(PlatformText.OpenInFolder, () => RunShellActionAsync(PlatformText.OpenInFolder, () => _platformShell.OpenFolder(fullPath)));
        AddAction("Copy path", () => CopyTextAsync(fullPath));
        flyout.ShowAt(button, showAtPointer: true);
    }

    private async Task OpenSubmoduleAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, SubmoduleItem item)
    {
        if (item.IsUninitialized)
        {
            var confirm = await new ConfirmDialog(
                "Submodule not initialized",
                $"Submodule '{item.Path}' is not initialized.",
                "Run Update submodules to initialize it?",
                "Update submodules",
                dangerous: false).ShowDialog<bool>(this);
            if (confirm)
            {
                await ExecuteCommandAsync(tab, "Updating submodules", (output, token) => tab.UpdateSubmodulesAsync(output, token));
            }

            return;
        }

        await viewModel.OpenWorktreeTabAsync(GetSubmoduleFullPath(tab, item));
    }

    private static string GetSubmoduleFullPath(RepoTabViewModel tab, SubmoduleItem item) =>
        Path.Combine(
            tab.RepoPath,
            item.Path.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));

    private async void OnWorktreeClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (DataContext is MainWindowViewModel viewModel
                && sender is Button { DataContext: WorktreeItem item })
            {
                await viewModel.OpenWorktreeTabAsync(item.Path);
            }
        }, "Open worktree");
    }

    private void CancelPendingBranchClick()
    {
        _branchClickTimer.Stop();
        _pendingBranchClick = null;
        _pendingBranchTab = null;
    }

    private void OnBranchClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel
            || viewModel.ActiveTab is not { } tab
            || sender is not Button { DataContext: BranchItem branch } button
            || string.IsNullOrEmpty(branch.Name))
        {
            return;
        }

        if (FindVisualAncestor<ListBoxItem>(button) is { } listItem)
        {
            SelectAndFocusListRow(listItem, NavigationMethod.Pointer);
        }

        _pendingBranchClick = branch;
        _pendingBranchTab = tab;
        _branchClickTimer.Stop();
        _branchClickTimer.Start();
    }

    private async void OnBranchClickTimerTick(object? sender, EventArgs e)
    {
        await RunUiAsync(async () =>
        {
            _branchClickTimer.Stop();
            var branch = _pendingBranchClick;
            var tab = _pendingBranchTab;
            _pendingBranchClick = null;
            _pendingBranchTab = null;
            if (branch is null
                || tab is null
                || DataContext is not MainWindowViewModel viewModel
                || !ReferenceEquals(viewModel.ActiveTab, tab)
                || !viewModel.Tabs.Contains(tab))
            {
                return;
            }

            await FocusBranchFromListAsync(tab, branch);
        }, "Open branch");
    }

    private async void OnBranchDoubleTapped(object? sender, TappedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            CancelPendingBranchClick();
            if (DataContext is not MainWindowViewModel viewModel
                || viewModel.ActiveTab is not { } tab
                || sender is not Button { DataContext: BranchItem branch }
                || string.IsNullOrEmpty(branch.Name))
            {
                return;
            }

            e.Handled = true;
            await ActivateBranchAsync(viewModel, tab, branch);
        }, "Branch");
    }

    private async Task ActivateBranchAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, BranchItem branch)
    {
        if (branch.IsCurrent)
        {
            await tab.FocusBranchAsync(branch.Name);
            return;
        }

        await ExecuteCommandAsync(tab, "Checkout", (_, token) => viewModel.CheckoutBranchAsync(tab, branch.Name, token));
    }

    private async void OnHistoryEditsClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.ActiveTab is { } tab)
        {
            await OpenHistoryEditsAsync(viewModel, tab);
        }
    }

    private async Task OpenHistoryEditsAsync(MainWindowViewModel viewModel, RepoTabViewModel tab)
    {
        await RunUiAsync(async () =>
        {
            await tab.PruneOldRewriteBackupsAsync();
            var backups = await tab.GetRewriteBackupsAsync();
            var action = await new RewriteBackupsDialog(backups).ShowDialog<RewriteBackupAction?>(this);
            if (action is null)
            {
                return;
            }

            if (action.Restore)
            {
                var confirm = await new ConfirmDialog(
                    "Restore backup",
                    $"Reset the current branch and working tree to backup {action.Backup.ShortSha} ({action.Backup.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss})?",
                    "Uncommitted changes will be lost.",
                    "Restore",
                    dangerous: true).ShowDialog<bool>(this);
                if (!confirm)
                {
                    return;
                }

                await ExecuteCommandAsync(tab, "Restore backup", (output, token) => tab.UndoRewriteAsync(action.Backup.RefName, output, token));
            }
            else
            {
                var confirm = await new ConfirmDialog(
                    "Delete backup",
                    $"Delete history backup {action.Backup.ShortSha} ({action.Backup.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm:ss})?",
                    null,
                    "Delete",
                    dangerous: true).ShowDialog<bool>(this);
                if (confirm)
                {
                    await ExecuteCommandAsync(tab, "Delete backup", (output, token) => tab.DeleteRewriteBackupAsync(action.Backup.RefName, output, token));
                }
            }
        }, "Backups");
    }

    private async Task ShowRewriteUndoAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, string operation)
    {
        if (!ReferenceEquals(viewModel.ActiveTab, tab))
        {
            return;
        }

        var result = tab.LastRewriteResult;
        if (result is null)
        {
            return;
        }

        if (result.HasConflicts)
        {
            await new ErrorDialog(
                "History rewrite conflict",
                "The rebase stopped with conflicts. Resolve them and press Continue or Abort in the banner.").ShowDialog(this);
            return;
        }

        var undo = await new ConfirmDialog(
            operation,
            $"{operation} completed. Undo the rewrite and return to {result.Backup.ShortSha}?",
            null,
            "Undo",
            dangerous: false).ShowDialog<bool>(this);
        if (!undo)
        {
            viewModel.StatusMessage = $"{operation} completed. Backup: {result.Backup.RefName}";
            return;
        }

        try
        {
            var head = await tab.Session.ReadHeadAsync();
            var status = await tab.Session.ReadStatusAsync();
            var changed = !string.Equals(head.Sha, result.HeadSha, StringComparison.OrdinalIgnoreCase)
                || status.Changes.Count > 0;
            if (changed)
            {
                var confirm = await new ConfirmDialog(
                    "Undo history edit",
                    "There are new commits or changes since the rewrite.",
                    "Reset hard to the backup and discard them?",
                    "Undo",
                    dangerous: true).ShowDialog<bool>(this);
                if (!confirm)
                {
                    return;
                }
            }
        }
        catch (GitException exception)
        {
            await new ErrorDialog("Undo history edit", FormatError(exception)).ShowDialog(this);
            return;
        }
        catch (Exception exception)
        {
            (Application.Current as App)?.LogCritical("Undo history edit", exception);
            await new ErrorDialog("Undo history edit", FormatError(exception)).ShowDialog(this);
            return;
        }

        await ExecuteCommandAsync(tab, "Undo history edit", (output, token) => tab.UndoRewriteAsync(result.Backup.RefName, output, token));
    }

    private static string GetWoodpileExecutablePath()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(processPath)
            && !string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }

        var fileName = OperatingSystem.IsWindows() ? "Woodpile.exe" : "Woodpile";
        return Path.Combine(AppContext.BaseDirectory, fileName);
    }

    private async Task<bool> EnsureRewriteReadyAsync(RepoTabViewModel tab)
    {
        if (tab.HasOperationBanner)
        {
            await new ErrorDialog(
                "Rewrite history",
                "Finish or abort the current merge/rebase before rewriting history.").ShowDialog(this);
            return false;
        }

        return true;
    }

    private async void OnRewordCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab
            && tab.SelectedCommit is { } commit)
        {
            await RewordCommitAsync(viewModel, tab, commit);
        }
    }

    private async Task RewordCommitAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, HistoryRow commit)
    {
        await RunUiAsync(async () =>
        {
            if (!await EnsureRewriteReadyAsync(tab))
            {
                return;
            }

            var message = string.Empty;
            try
            {
                message = await tab.Session.ReadBodyAsync(commit.Sha);
            }
            catch (GitException exception)
            {
                await new ErrorDialog("Reword commit", FormatError(exception)).ShowDialog(this);
                return;
            }

            var result = await new CommitMessageDialog("Reword commit", message).ShowDialog<string?>(this);
            if (result is null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(result))
            {
                await new ErrorDialog("Reword commit", "Commit message is required.").ShowDialog(this);
                return;
            }

            var error = await ExecuteCommandAsync(
                tab,
                "Reword commit",
                (output, token) => tab.RewordCommitAsync(commit.Sha, result.TrimEnd(), GetWoodpileExecutablePath(), output, token));
            if (string.IsNullOrEmpty(error))
            {
                await ShowRewriteUndoAsync(viewModel, tab, "Reword commit");
            }
        }, "Reword commit");
    }

    private async void OnFixupCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab
            && tab.SelectedCommit is { } commit)
        {
            await FixupCommitAsync(viewModel, tab, commit);
        }
    }

    private async Task FixupCommitAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, HistoryRow commit)
    {
        await RunUiAsync(async () =>
        {
            if (!await EnsureRewriteReadyAsync(tab))
            {
                return;
            }

            var confirm = await new ConfirmDialog(
                "Fixup with previous",
                $"Squash commit {commit.ShortSha} '{commit.Subject}' into its previous commit?",
                "The previous commit message is kept.",
                "Fixup",
                dangerous: false).ShowDialog<bool>(this);
            if (!confirm)
            {
                return;
            }

            var error = await ExecuteCommandAsync(
                tab,
                "Fixup commit",
                (output, token) => tab.FixupCommitAsync(commit.Sha, GetWoodpileExecutablePath(), output, token));
            if (string.IsNullOrEmpty(error))
            {
                await ShowRewriteUndoAsync(viewModel, tab, "Fixup commit");
            }
        }, "Fixup commit");
    }

    private async void OnDropCommitClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && viewModel.ActiveTab is { } tab
            && tab.SelectedCommit is { } commit)
        {
            await DropCommitAsync(viewModel, tab, commit);
        }
    }

    private async Task DropCommitAsync(MainWindowViewModel viewModel, RepoTabViewModel tab, HistoryRow commit)
    {
        await RunUiAsync(async () =>
        {
            if (!await EnsureRewriteReadyAsync(tab))
            {
                return;
            }

            var files = string.Equals(tab.SelectedCommit?.Sha, commit.Sha, StringComparison.OrdinalIgnoreCase)
                ? tab.CommitFiles.Select(file => file.Path).ToList()
                : (await tab.Session.ReadCommitFileChangesAsync(commit.Sha)).Select(change => change.Path).ToList();
            var confirm = await new ConfirmDialog(
                "Drop commit",
                $"Drop commit {commit.ShortSha} '{commit.Subject}'?",
                files.Count == 0 ? "This commit has no file changes." : "Files changed by this commit:",
                "Drop commit",
                dangerous: true,
                files.Count == 0 ? null : files).ShowDialog<bool>(this);
            if (!confirm)
            {
                return;
            }

            var error = await ExecuteCommandAsync(
                tab,
                "Drop commit",
                (output, token) => tab.DropCommitAsync(commit.Sha, GetWoodpileExecutablePath(), output, token));
            if (string.IsNullOrEmpty(error))
            {
                await ShowRewriteUndoAsync(viewModel, tab, "Drop commit");
            }
        }, "Drop commit");
    }

    private async void OnCopyShaClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            var sha = (DataContext as MainWindowViewModel)?.ActiveTab?.SelectedCommit?.Sha;
            if (string.IsNullOrEmpty(sha))
            {
                return;
            }

            await CopyTextAsync(sha);
        }, "Copy commit SHA");
    }

    private async void OnRecentRepositorySelected(object? sender, SelectionChangedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is not ListBox { SelectedItem: RecentRepoItem item } listBox)
            {
                return;
            }

            listBox.SelectedItem = null;
            if (DataContext is MainWindowViewModel viewModel)
            {
                await viewModel.OpenRepositoryAsync(item.Path);
            }
        }, "Open repository");
    }

    private async void OnRetryFailedRepositoryClick(object? sender, RoutedEventArgs e)
    {
        await RunUiAsync(async () =>
        {
            if (sender is Button { DataContext: FailedRepositoryItem item } && DataContext is MainWindowViewModel viewModel)
            {
                await viewModel.RetryFailedRepositoryAsync(item);
            }
        }, "Open repository");
    }

    private void OnRemoveFailedRepositoryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: FailedRepositoryItem item } && DataContext is MainWindowViewModel viewModel)
        {
            viewModel.RemoveFailedRepository(item);
        }
    }
}
