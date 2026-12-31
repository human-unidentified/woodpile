using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Woodpile.App.Controls;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Flows;
using Woodpile.Git.Running;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;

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
    private const double CommandLogFloorHeight = 96;
    private const double CommandLogMaxHeightRatio = 0.4;
    private const double ListHeightRatio = 0.4;
    private const double RecentListMinMaxHeight = 180;
    private const double ConflictListMaxHeight = 140;
    private const double ProgressLogMinHeight = 110;
    private const double BottomCommitHeaderHeightRatio = 0.45;
    // The splitter above the Files label and the space around the label.
    private const double FilesLabelMargin = 16;
    // Message lines in the header and file rows below it, from the normal form to the compact ones.
    private static readonly (int BodyLines, int FileRows)[] BottomDetailsForms = [(2, 3), (1, 2)];
    private static readonly (int BodyLines, int FileRows)[] FixedDetailsForms = [(3, 3), (2, 2), (1, 2)];
    private const double MinClickTargetHeight = 24;

    private LayoutMode _currentLayout = LayoutMode.Bottom;
    private bool _offDetailsOpen;
    private bool _sidebarOverlayOpen;
    private bool _layoutApplied;
    private bool _settingsApplied;
    private bool _enforcingConstraints;
    private bool _skipSessionSaveOnClose;
    private SidebarMode? _currentSidebarMode;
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
    private RepoTabViewModel? _placedTab;
    private readonly ConditionalWeakTable<RepoTabViewModel, TabPlace> _tabPlaces = [];
    private readonly ConditionalWeakTable<RepoTabViewModel, SidebarFilterPlace> _sidebarFilterPlaces = [];
    private readonly ConditionalWeakTable<RepoTabViewModel, SidebarFilterPendingPlace> _sidebarFilterPending = [];
    private readonly ConditionalWeakTable<RepoTabViewModel, object> _sidebarFilterTabs = [];
    private bool _syncingSidebarSelection;
    private bool _restoringSidebarSelection;
    private Vector _sidebarRowsOffset;
    private readonly List<(ListBox List, string? Selected, string? Focused)> _sidebarRowKeys = [];
    private bool _syncingHistorySelection;
    private bool _syncingChangeSelection;
    private bool _historyGraphDragMoved;
    private readonly ReusedRowTemplate _historyRowTemplate;
    private readonly ReusedRowTemplate _historyCompactRowTemplate;
    private double _commandLogHeight = CommandLogMinHeight;
    private readonly double _defaultMinHeight;
    private double _baseMinHeight;
    private Control? _focusBeforeProgress;
    private readonly FindShortcut _findShortcut;
    private bool _scrollProgressLogToEnd;
    private string _settingsPage = "General";
    private SettingsDialog? _settingsDialog;
    private RepoBrowserWindows? _browserWindows;
    private RepoBrowserFileFlow? _browserFlow;

    public MainWindow()
    {
        InitializeComponent();
        CommandLogHost.Owner = this;
        _findShortcut = new FindShortcut(this, MainMenu);
        SplitButtonMenu.Attach(PullButton, PullMenuButton);
        _historyRowTemplate = new(HistoryList, (IDataTemplate)Resources["HistoryRowSingleTemplate"]!);
        _historyCompactRowTemplate = new(HistoryList, (IDataTemplate)Resources["HistoryRowCompactTemplate"]!);
        _baseMinHeight = _defaultMinHeight = MinHeight;
        _branchClickTimer.OnTick(OnBranchClickTimerTick);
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
        AddHandler(InputElement.KeyDownEvent, OnAnyKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(InputElement.PointerPressedEvent, (_, _) => _userInputCount++, RoutingStrategies.Tunnel, handledEventsToo: true);
        SidebarBorder.AddHandler(InputElement.KeyDownEvent, OnSidebarKeyDown, RoutingStrategies.Tunnel);
        HistoryList.AddHandler(InputElement.KeyDownEvent, OnHistoryKeyDown, RoutingStrategies.Tunnel);
        StagedChangesList.AddHandler(InputElement.KeyDownEvent, OnChangesListKeyDown, RoutingStrategies.Tunnel);
        UnstagedChangesList.AddHandler(InputElement.KeyDownEvent, OnChangesListKeyDown, RoutingStrategies.Tunnel);
        CommitFilesList.AddHandler(InputElement.KeyDownEvent, OnCommitFilesKeyDown, RoutingStrategies.Tunnel);
        CommitFilesList.SizeChanged += OnCommitFilesSizeChanged;
        CommitMessageBox.AddHandler(InputElement.KeyDownEvent, OnCommitMessageKeyDown, RoutingStrategies.Tunnel);
        if (Shortcuts.IsMacOS)
        {
            ApplyPlatformMenuGestures(MainMenu.Items);
        }
        DetailsPlaceholderHint.Text = Shortcuts.Format("Ctrl+click a second commit to compare two commits");

        BranchTipHint.Text = Shortcuts.Format("Switch branch or create a new one. Shortcut: Ctrl+Shift+B");
        CommitTipHint.Text = Shortcuts.Format("Create the commit from the staged changes. Shortcut: Ctrl+Enter in the commit message box");
        ToolTip.SetTip(CommitMenuItem, Shortcuts.Format("Show Changes. Ctrl+Enter commits from the commit message box."));
        ToolTip.SetTip(StageAllButton, "Stage all unstaged changes. Shortcut: Ctrl+Shift+S");
        ToolTip.SetTip(SidebarPinButton, "Toggle sidebar pin. Shortcut: Ctrl+B");
        if (Shortcuts.IsMacOS)
        {
            ApplyPlatformTips();
        }

        WorkspaceGrid.SizeChanged += (_, _) => EnforceLayoutConstraints();
        MainContentGrid.SizeChanged += (_, _) => EnforceLayoutConstraints();
        DetailsInnerGrid.SizeChanged += (_, _) => EnforceLayoutConstraints();
        ChangesGrid.SizeChanged += (_, _) => EnforceLayoutConstraints();
        DetailsBorder.SizeChanged += (_, _) => UpdateCommitHeaderHeight();
        // The diff splitter of the Right layout changes this height only. A font change changes the label row.
        FilesBorder.SizeChanged += (_, _) => UpdateCommitHeaderHeight();
        CommitFilesHeader.SizeChanged += (_, _) => UpdateCommitHeaderHeight();
        CommitBodyText.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty)
            {
                CommitBodyScrollViewer.Offset = default;
            }
        };
        FileHistoryGrid.SizeChanged += (_, _) => EnforceLayoutConstraints();
        WorkspaceGrid.LayoutUpdated += (_, _) => EnforceLayoutConstraints();
        MainContentGrid.LayoutUpdated += (_, _) => EnforceLayoutConstraints();
        DetailsInnerGrid.LayoutUpdated += (_, _) => EnforceLayoutConstraints();
        ChangesGrid.LayoutUpdated += (_, _) => EnforceLayoutConstraints();
        ChangesGrid.LayoutUpdated += (_, _) =>
        {
            FitChangesColumn();
            FitChangesDiffHeader();
        };
        FileHistoryGrid.LayoutUpdated += (_, _) => EnforceLayoutConstraints();
        BlameHost.OptimizeRequested += (_, _) => OnOptimizeRepositoryClick(this, new RoutedEventArgs());
        SizeChanged += (_, e) => UpdateHeightLimits(e.NewSize.Height);
        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
        SidebarScrollViewer.LayoutUpdated += (_, _) => TryRestoreSidebarScroll();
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
        viewModel.PropertyChanging += OnViewModelPropertyChanging;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        AttachHistorySelectionSync(viewModel.ActiveTab);
        ApplyLoadedSettings(viewModel);
        UpdateWindowTitle(viewModel);
        AppFocus.Watch(this, viewModel);
    }

    // After the change the lists already have the rows of the new tab.
    private void OnViewModelPropertyChanging(object? sender, PropertyChangingEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.ActiveTab))
        {
            SaveTabPlace();
        }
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
            _historySelectionTab.HistoryRowsReplacing -= OnHistoryRowsReplacing;
            _historySelectionTab.HistoryRowsReplaced -= OnHistoryRowsReplaced;
            _historySelectionTab.HistorySelectionRestored -= OnHistorySelectionRestored;
            _historySelectionTab.HistoryLabelsUpdated -= OnHistoryLabelsUpdated;
            var firstVisible = _tabPlaces.TryGetValue(_historySelectionTab, out var place) ? place.History : null;
            // A reload in the background keeps the old rows until this commit is loaded.
            _historySelectionTab.FirstVisibleRow = () => firstVisible;
            _historySelectionTab.SidebarRowsChanging -= OnActiveTabSidebarRowsChanging;
            _historySelectionTab.SidebarRowsChanged -= OnActiveTabSidebarRowsChanged;
            _historySelectionTab.CommitDetails.PropertyChanged -= OnCommitDetailsPropertyChanged;
            _historySelectionTab.CommitDetails.CommitSelectionChanged -= OnCommitSelectionChanged;
            _historySelectionTab.CommitDetails.CommitRowsShown -= ShowCommitRows;
            _historySelectionTab.CommitDetails.CommitRowsClearing -= OnCommitRowsClearing;
            _historySelectionTab.ChangeRowsChanging -= OnChangeRowsChanging;
            _historySelectionTab.ChangeRowsChanged -= OnChangeRowsChanged;
        }

        _historySelectionTab = tab;
        _placedTab = null;
        _changeListViews = null;
        if (tab is not null)
        {
            tab.PropertyChanged += OnActiveTabPropertyChanged;
            tab.StatusApplied += OnActiveTabStatusApplied;
            tab.HistoryRowsReplacing += OnHistoryRowsReplacing;
            tab.HistoryRowsReplaced += OnHistoryRowsReplaced;
            tab.HistorySelectionRestored += OnHistorySelectionRestored;
            tab.HistoryLabelsUpdated += OnHistoryLabelsUpdated;
            // Until ShowTabPlace runs, the list does not show the place of this tab yet.
            tab.FirstVisibleRow = () => ReferenceEquals(_placedTab, tab)
                ? FirstVisibleHistoryRow()
                : _tabPlaces.TryGetValue(tab, out var saved) ? saved.History : null;
            SubscribeSidebarFilterPlace(tab);
            tab.SidebarRowsChanging += OnActiveTabSidebarRowsChanging;
            tab.SidebarRowsChanged += OnActiveTabSidebarRowsChanged;
            tab.CommitDetails.PropertyChanged += OnCommitDetailsPropertyChanged;
            tab.CommitDetails.CommitSelectionChanged += OnCommitSelectionChanged;
            tab.CommitDetails.CommitRowsShown += ShowCommitRows;
            tab.CommitDetails.CommitRowsClearing += OnCommitRowsClearing;
            tab.ChangeRowsChanging += OnChangeRowsChanging;
            tab.ChangeRowsChanged += OnChangeRowsChanged;
            ApplyGraphColumnWidth(tab);
        }

        ApplyOverlayEnabledState(tab);
        if (tab is not null)
        {
            Dispatcher.UIThread.Post(() => ShowTabPlace(tab));
            // Posted: the file lists must have the items of the new tab first.
            Dispatcher.UIThread.Post(() => ApplyChangeSelection(tab));
            Dispatcher.UIThread.Post(() =>
            {
                ApplyCommitSelection();
                ShowCommitRows(0, reveal: true);
            });
        }
    }

    private void SaveTabPlace()
    {
        // After two switches in a row the lists do not show the place of this tab yet.
        if (_historySelectionTab is { } tab && ReferenceEquals(_placedTab, tab))
        {
            _tabPlaces.AddOrUpdate(
                tab,
                new TabPlace(
                    FirstVisibleHistoryRow(),
                    tab.CommitDetails.SelectedCommit?.Sha,
                    SidebarScrollViewer.Offset.Y,
                    SidebarScrollViewer.Offset.Y > 0 ? FirstVisibleSidebarRow() : null));
        }
    }

    private void ShowTabPlace(RepoTabViewModel tab)
    {
        if (!ReferenceEquals(_historySelectionTab, tab))
        {
            return;
        }

        SyncHistorySelectionFromViewModel();
        if (_tabPlaces.TryGetValue(tab, out var place))
        {
            if (place.CanRestoreHistory(tab.CommitDetails.SelectedCommit?.Sha, IndexOfShownCommit))
            {
                RestoreHistoryPlace(place.History);
            }

            RestoreSidebarPlace(new Vector(0, place.SidebarOffset), place.Sidebar);
        }

        _placedTab = tab;
        ApplyPendingSidebarFilterPlace(tab);
    }

    private void OnActiveTabStatusApplied()
    {
        if (_historySelectionTab is { } tab)
        {
            ApplyChangeSelection(tab);
            RestoreChangeListViews();
        }
    }

    private void OnCommitDetailsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CommitDetailsViewModel.SelectedCommit))
        {
            SyncHistorySelectionFromViewModel();
        }
    }

    private void OnActiveTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RepoTabViewModel.HistoryItems))
        {
            Dispatcher.UIThread.Post(SyncHistorySelectionFromViewModel);
        }
        else if (e.PropertyName == nameof(RepoTabViewModel.MaxGraphLane))
        {
            ApplyGraphColumnWidth(sender as RepoTabViewModel);
        }
        else if (e.PropertyName is nameof(RepoTabViewModel.IsChangesView) or nameof(RepoTabViewModel.IsFileHistoryView) or nameof(RepoTabViewModel.IsBlameView))
        {
            ApplyOverlayEnabledState(sender as RepoTabViewModel);
            if (e.PropertyName == nameof(RepoTabViewModel.IsBlameView) && (sender as RepoTabViewModel)?.IsBlameView == true)
            {
                Dispatcher.UIThread.Post(BlameHost.FocusLines, DispatcherPriority.Loaded);
            }
        }
        else if (e.PropertyName == nameof(RepoTabViewModel.Title)
            && DataContext is MainWindowViewModel titleViewModel)
        {
            UpdateWindowTitle(titleViewModel);
        }
    }

    private void ApplyOverlayEnabledState(RepoTabViewModel? tab)
    {
        var overlayOpen = tab is not null && (tab.IsChangesView || tab.IsFileHistoryView || tab.IsBlameView);
        HistoryGrid.IsEnabled = !overlayOpen;
        HistoryDetailsSplitter.IsEnabled = !overlayOpen;
        DetailsBorder.IsEnabled = !overlayOpen;
        FileHistoryOverlay.IsEnabled = tab is not { IsBlameView: true };
        ChangesOverlay.IsEnabled = tab is not { IsFileHistoryView: true } and not { IsBlameView: true };
    }

    private void UpdateHeightLimits(double windowHeight)
    {
        var limit = windowHeight * ListHeightRatio;
        RecentList.MaxHeight = Math.Max(RecentListMinMaxHeight, limit);
        ProgressLogBox.MaxHeight = Math.Max(ProgressLogMinHeight, limit);
        // Two rows at the minimum size, so the commit details stay visible below the banner.
        var conflictRows = 2 * UiTokens.Size("HistoryRowHeight");
        ConflictFilesList.MaxHeight = Math.Clamp(
            windowHeight - _baseMinHeight + conflictRows,
            conflictRows,
            Math.Max(ConflictListMaxHeight, conflictRows));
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
            ApplyPendingWindowPlacement(viewModel);
            if (!await EnsureSupportedGitAsync(viewModel))
            {
                _skipSessionSaveOnClose = true;
                Close();
                return;
            }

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
                location = await viewModel.CreateGitLocator().LocateAsync(configuredPath);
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

        // A native picker is modal but no owned dialog: a queued single-instance folder waits for it.
        using var modal = BeginSingleInstanceModal();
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
        ApplyColors(viewModel);
        ApplyFontSettings(viewModel);
        ApplyCommandLogRow(viewModel.IsCommandLogVisible);
        ApplyLayout(viewModel.Layout);
        ApplySidebarMode(viewModel.SidebarMode);
        ApplyHistoryColumnWidths(viewModel);
        ApplyGraphColumnWidth(viewModel.ActiveTab);
        ApplyWindowPlacement(viewModel);
        _pendingSidebarScrollOffset = Math.Max(0, viewModel.SidebarScrollOffset);
        _restoreSidebarScroll = _pendingSidebarScrollOffset > 0;
        _settingsApplied = true;
    }

    internal async Task CopyTextAsync(string text) =>
        await ClipboardCopy.TrySetTextAsync(this, text, exception =>
        {
            if (DataContext is MainWindowViewModel viewModel)
            {
                viewModel.StatusMessage = ViewErrors.Failed("Could not copy to the clipboard. Try again.", exception);
            }
        });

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

    private async void OnOpenRepositoryClick(object? sender, RoutedEventArgs e) =>
        await RunUiAsync(OpenRepositoryPickerAsync, "Open repository");

    private async Task OpenRepositoryPickerAsync()
    {
        var storageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storageProvider is null)
        {
            return;
        }

        // A native picker is modal but no owned dialog: a queued single-instance folder waits for it.
        using var modal = BeginSingleInstanceModal();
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

    private async void OnCloseTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RepoTabViewModel tab } && DataContext is MainWindowViewModel viewModel)
        {
            await RunUiAsync(() => RequestCloseTabAsync(viewModel, tab), "Close tab");
        }
    }

    private void OnNextTabMenuClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            SwitchTab(viewModel, 1);
        }
    }

    private void OnPreviousTabMenuClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            SwitchTab(viewModel, -1);
        }
    }

    private async void OnCloseTabMenuClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            await RunUiAsync(() => CloseActiveTabAsync(viewModel), "Close tab");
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
        var menu = new MenuBuilder(flyout, RunUiAsync);
        menu.Item("Rename tab...", () => RenameTabAsync(viewModel, tab));
        menu.Item("Copy path", () => CopyTextAsync(tab.RepoPath));
        menu.Item(PlatformText.ShowInFolder, () => RunShellActionAsync(PlatformText.ShowInFolder, () => _platformShell.OpenFolder(tab.RepoPath)));
        menu.Item("Close", () => RequestCloseTabAsync(viewModel, tab));
        menu.Item("Close other tabs", async () =>
        {
            foreach (var other in viewModel.Tabs.Where(candidate => !ReferenceEquals(candidate, tab)).ToList())
            {
                await RequestCloseTabAsync(viewModel, other);
            }
        }, isEnabled: viewModel.Tabs.Count > 1);
        flyout.ShowAt(anchor, showAtPointer: true);
    }

    private async Task RenameTabAsync(MainWindowViewModel viewModel, RepoTabViewModel tab)
    {
        var current = viewModel.GetRepositorySettings(tab.RepoPath).DisplayName;
        var name = await new TextPromptDialog(
            "Rename tab",
            $"Tab name for '{tab.RepoPath}':",
            current, "Rename").ShowDialog<string?>(this);
        if (name is null)
        {
            return;
        }

        viewModel.SetRepositoryDisplayName(tab.RepoPath, name);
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
            await tab.RefreshByUserAsync();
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

    private void OnBrowseFilesClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { CanRunCommands: true, ActiveTab: { } tab })
        {
            OpenBrowserWindow(tab);
        }
    }

    private RepoBrowserFileFlow BrowserFlow => _browserFlow ??= new(ReserveBrowserRequest, OpenBrowserRequest);

    private void OpenBrowserWindow(RepoTabViewModel tab, string? reference = null)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            BrowserWindows(viewModel).Open(tab, reference);
        }
    }

    private long ReserveBrowserRequest() =>
        DataContext is MainWindowViewModel viewModel ? BrowserWindows(viewModel).ReserveVersion() : 0;

    private void OpenBrowserRequest(RepoTabViewModel tab, BrowserOpenRequest request, long version)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            BrowserWindows(viewModel).Open(tab, request, version);
        }
    }

    private RepoBrowserWindows BrowserWindows(MainWindowViewModel viewModel) =>
        _browserWindows ??= new RepoBrowserWindows(viewModel, OptimizeRepositoryFromBrowserAsync);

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

    internal Task RunUiAsync(Func<Task> action, string what) =>
        UiErrorBoundary.RunUiAsync(this, action, what);

    private async Task RunDialogCommandAsync(Func<Task> action, string what)
    {
        if (DataContext is MainWindowViewModel { ActiveTab: { } tab } viewModel)
        {
            await RunUiAsync(async () =>
            {
                try
                {
                    await tab.DialogCommands.RunAsync(action);
                }
                catch (Exception exception) when (exception is not OperationCanceledException && !ReferenceEquals(viewModel.ActiveTab, tab))
                {
                    // A dialog here would look like an error of the tab that the user sees now.
                    if (viewModel.Tabs.Contains(tab))
                    {
                        viewModel.StatusMessage = ViewErrors.Failed($"{what} did not finish in {tab.Title}. Try again.", exception);
                    }
                }
            }, what);
        }
    }

    /// <summary>Opens a dialog after a read. It opens nothing when the user left the tab during the read.</summary>
    private Task<T> ShowTabDialogAsync<T>(RepoTabViewModel tab, Window dialog)
    {
        ((MainWindowViewModel)DataContext!).BeginDialog(tab);
        return dialog.ShowDialog<T>(this);
    }

    private Task ShowTabDialogAsync(RepoTabViewModel tab, Window dialog) => ShowTabDialogAsync<object?>(tab, dialog);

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
