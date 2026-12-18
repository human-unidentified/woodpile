using System.Collections.ObjectModel;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.Core.Git;
using Woodpile.Core.Infra;
using Woodpile.Core.Ops;

namespace Woodpile.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private const string DefaultStatusMessage =
        "fsmonitor: off   commit-graph: off   Layout: Bottom | Ctrl+1/2/3   Sidebar: pinned | Ctrl+B";

    private readonly SettingsStore _settingsStore;
    private GitRunner? _gitRunner;
    private bool _suppressSave;
    private Settings? _loadedSettings;

    [ObservableProperty]
    private RepoTabViewModel? _activeTab;

    [ObservableProperty]
    private bool _hasActiveTab;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private bool _hasRecent;

    [ObservableProperty]
    private bool _hasNoRecent = true;

    [ObservableProperty]
    private string _statusMessage = DefaultStatusMessage;

    [ObservableProperty]
    private string _layout = "Bottom";

    [ObservableProperty]
    private string _sidebarMode = "Pinned";

    [ObservableProperty]
    private bool _sidebarWorkingCopyExpanded = true;

    [ObservableProperty]
    private bool _sidebarBranchesExpanded = true;

    [ObservableProperty]
    private bool _sidebarWorktreesExpanded = true;

    [ObservableProperty]
    private bool _sidebarRemotesExpanded;

    [ObservableProperty]
    private bool _sidebarTagsExpanded;

    [ObservableProperty]
    private bool _sidebarStashExpanded;

    [ObservableProperty]
    private bool _sidebarSubmodulesExpanded;

    [ObservableProperty]
    private double _sidebarScrollOffset;

    [ObservableProperty]
    private string _theme = "System";

    [ObservableProperty]
    private string _themeStatus = "Theme: System";

    [ObservableProperty]
    private double _sidebarWidth = 260;

    [ObservableProperty]
    private double _historyHeight = 220;

    [ObservableProperty]
    private double _filesWidth = 320;

    [ObservableProperty]
    private double _rightDetailsWidth = 380;

    [ObservableProperty]
    private double _rightFilesHeight = 170;

    [ObservableProperty]
    private double _offFilesWidth = 320;

    [ObservableProperty]
    private double _changesListWidth = 380;

    public double HistoryGraphColumnWidth { get; private set; } = 120;

    public double HistoryAuthorColumnWidth { get; private set; } = 180;

    public double HistoryDateColumnWidth { get; private set; } = 140;

    public double HistoryCommitColumnWidth { get; private set; } = 80;

    public int? WindowX { get; private set; }

    public int? WindowY { get; private set; }

    public double? WindowWidth { get; private set; }

    public double? WindowHeight { get; private set; }

    public bool WindowMaximized { get; private set; }

    public bool FetchFromAllRemotes { get; set; } = true;

    public bool FetchPrune { get; set; } = true;

    public bool FetchAllTags { get; set; } = true;

    public bool FetchOverwriteTags { get; set; }

    public string PullRemote { get; set; } = "origin";

    public bool PullCommitMerged { get; set; } = true;

    public bool PullIncludeMessages { get; set; }

    public bool PullNoFastForward { get; set; }

    public bool PullRebase { get; set; }

    public string PushRemote { get; set; } = "origin";

    public bool PushTrack { get; set; } = true;

    public bool PushAllTags { get; set; }

    public bool PushForce { get; set; }

    public bool ShowFullOutput { get; set; }

    public int WorktreeActiveThresholdMinutes { get; private set; } = 10;

    public MainWindowViewModel()
        : this(new SettingsStore(AppPaths.ForCurrentProcess().SettingsPath))
    {
    }

    public MainWindowViewModel(SettingsStore settingsStore)
    {
        _settingsStore = settingsStore;
    }

    public ObservableCollection<RepoTabViewModel> Tabs { get; } = [];

    public ObservableCollection<string> RecentRepositories { get; } = [];

    public void LoadPreferences()
    {
        if (_loadedSettings is not null)
        {
            return;
        }

        var settings = _settingsStore.Load();
        _loadedSettings = settings;
        _suppressSave = true;
        try
        {
            Layout = NormalizeLayout(settings.Layout.Mode);
            SidebarMode = NormalizeSidebarMode(settings.Sidebar.Mode);
            SidebarWorkingCopyExpanded = settings.Sidebar.Sections.WorkingCopy;
            SidebarBranchesExpanded = settings.Sidebar.Sections.Branches;
            SidebarWorktreesExpanded = settings.Sidebar.Sections.Worktrees;
            SidebarRemotesExpanded = settings.Sidebar.Sections.Remotes;
            SidebarTagsExpanded = settings.Sidebar.Sections.Tags;
            SidebarStashExpanded = settings.Sidebar.Sections.Stash;
            SidebarSubmodulesExpanded = settings.Sidebar.Sections.Submodules;
            SidebarScrollOffset = settings.Sidebar.ScrollOffset is > 0 and < 100000 ? settings.Sidebar.ScrollOffset : 0;
            Theme = NormalizeTheme(settings.Ui.Theme);
            ThemeStatus = $"Theme: {Theme}";
            SidebarWidth = settings.Sidebar.Width > 80 ? settings.Sidebar.Width : 260;
            HistoryHeight = settings.Layout.HistoryHeight > 80 ? settings.Layout.HistoryHeight : 220;
            FilesWidth = settings.Layout.FilesWidth > 80 ? settings.Layout.FilesWidth : 320;
            RightDetailsWidth = settings.Layout.RightDetailsWidth > 120 ? settings.Layout.RightDetailsWidth : 380;
            RightFilesHeight = settings.Layout.RightFilesHeight > 60 ? settings.Layout.RightFilesHeight : 170;
            OffFilesWidth = settings.Layout.OffFilesWidth > 80 ? settings.Layout.OffFilesWidth : 320;
            ChangesListWidth = settings.Layout.ChangesListWidth > 200 ? settings.Layout.ChangesListWidth : 380;
            HistoryGraphColumnWidth = settings.Layout.HistoryColumns.Graph > 40 ? settings.Layout.HistoryColumns.Graph : 120;
            HistoryAuthorColumnWidth = settings.Layout.HistoryColumns.Author > 40 ? settings.Layout.HistoryColumns.Author : 180;
            HistoryDateColumnWidth = settings.Layout.HistoryColumns.Date > 40 ? settings.Layout.HistoryColumns.Date : 140;
            HistoryCommitColumnWidth = settings.Layout.HistoryColumns.Commit > 40 ? settings.Layout.HistoryColumns.Commit : 80;
            WindowX = settings.Window.X;
            WindowY = settings.Window.Y;
            WindowWidth = settings.Window.Width is > 200 and < 100000 ? settings.Window.Width : null;
            WindowHeight = settings.Window.Height is > 150 and < 100000 ? settings.Window.Height : null;
            WindowMaximized = settings.Window.Maximized;
            FetchFromAllRemotes = settings.Fetch.FromAllRemotes;
            FetchPrune = settings.Fetch.Prune;
            FetchAllTags = settings.Fetch.AllTags;
            FetchOverwriteTags = settings.Fetch.OverwriteTags;
            PullRemote = settings.Pull.Remote;
            PullCommitMerged = settings.Pull.CommitMerged;
            PullIncludeMessages = settings.Pull.IncludeMessages;
            PullNoFastForward = settings.Pull.NoFastForward;
            PullRebase = settings.Pull.Rebase;
            PushRemote = settings.Push.Remote;
            PushTrack = settings.Push.Track;
            PushAllTags = settings.Push.AllTags;
            PushForce = settings.Push.Force;
            ShowFullOutput = settings.Ui.ShowFullOutput;
            WorktreeActiveThresholdMinutes = settings.Worktree.ActiveThresholdMinutes is > 0 and <= 1440
                ? settings.Worktree.ActiveThresholdMinutes
                : 10;
        }
        finally
        {
            _suppressSave = false;
        }
    }

    public async Task InitializeAsync()
    {
        LoadPreferences();
        var settings = _loadedSettings!;
        _suppressSave = true;
        try
        {
            foreach (var path in settings.RecentRepositories)
            {
                if (!string.IsNullOrWhiteSpace(path) && !RecentRepositories.Any(existing => PathsEqual(existing, path)))
                {
                    RecentRepositories.Add(path);
                }
            }

            UpdateRecentState();

            foreach (var path in settings.OpenRepositories)
            {
                if (!string.IsNullOrWhiteSpace(path))
                {
                    await OpenTabInternalAsync(path);
                }
            }

            if (!string.IsNullOrWhiteSpace(settings.ActiveRepository))
            {
                ActiveTab = Tabs.FirstOrDefault(tab => PathsEqual(tab.RepoPath, settings.ActiveRepository))
                    ?? Tabs.FirstOrDefault();
            }
            else
            {
                ActiveTab = Tabs.FirstOrDefault();
            }
        }
        finally
        {
            _suppressSave = false;
            UpdateState();
            SaveSettings();
        }
    }

    public async Task OpenRepositoryAsync(string path)
    {
        var tab = await OpenTabInternalAsync(path);
        if (tab is null)
        {
            return;
        }

        ActiveTab = tab;
        AddRecent(tab.RepoPath);
        UpdateState();
        SaveSettings();
    }

    public async Task OpenWorktreeTabAsync(string path)
    {
        var tab = await OpenTabInternalAsync(path);
        if (tab is null)
        {
            return;
        }

        ActiveTab = tab;
        UpdateState();
        SaveSettings();
    }

    public void SetLayout(string layout)
    {
        var normalized = NormalizeLayout(layout);
        if (string.Equals(Layout, normalized, StringComparison.Ordinal))
        {
            return;
        }

        Layout = normalized;
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    public void SetSidebarMode(string mode)
    {
        var normalized = NormalizeSidebarMode(mode);
        if (string.Equals(SidebarMode, normalized, StringComparison.Ordinal))
        {
            return;
        }

        SidebarMode = normalized;
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    public void SetTheme(string theme)
    {
        var normalized = NormalizeTheme(theme);
        if (string.Equals(Theme, normalized, StringComparison.Ordinal))
        {
            return;
        }

        Theme = normalized;
        ThemeStatus = $"Theme: {normalized}";
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    public void PersistPreferences() => SaveSettings();

    public void UpdateHistoryColumnWidths(HistoryColumnWidths widths)
    {
        HistoryGraphColumnWidth = Math.Max(60, widths.GraphWidth.Value);
        HistoryAuthorColumnWidth = Math.Max(40, widths.AuthorWidth.Value);
        HistoryDateColumnWidth = Math.Max(40, widths.DateWidth.Value);
        HistoryCommitColumnWidth = Math.Max(40, widths.CommitWidth.Value);
    }

    public void SaveLayoutSizes(
        double sidebarWidth,
        double historyHeight,
        double filesWidth,
        double rightDetailsWidth,
        double rightFilesHeight,
        double offFilesWidth,
        double changesListWidth)
    {
        SidebarWidth = Math.Max(120, sidebarWidth);
        HistoryHeight = Math.Max(80, historyHeight);
        FilesWidth = Math.Max(120, filesWidth);
        RightDetailsWidth = Math.Max(180, rightDetailsWidth);
        RightFilesHeight = Math.Max(80, rightFilesHeight);
        OffFilesWidth = Math.Max(120, offFilesWidth);
        ChangesListWidth = Math.Max(200, changesListWidth);
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    public void SaveWindowPlacement(int x, int y, double width, double height, bool maximized)
    {
        WindowX = x;
        WindowY = y;
        WindowWidth = Math.Max(200, width);
        WindowHeight = Math.Max(150, height);
        WindowMaximized = maximized;
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    public void CloseTab(RepoTabViewModel tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        var wasActive = ReferenceEquals(ActiveTab, tab);
        Tabs.RemoveAt(index);
        tab.CancelHistoryLoad();
        tab.DisposeWatcher();

        if (wasActive)
        {
            ActiveTab = index > 0 ? Tabs[index - 1] : Tabs.FirstOrDefault();
        }

        UpdateState();
        SaveSettings();
    }

    public void CloseTabsForPath(string path)
    {
        foreach (var tab in Tabs.Where(tab => PathsEqual(tab.RepoPath, path)).ToList())
        {
            CloseTab(tab);
        }
    }

    partial void OnActiveTabChanged(RepoTabViewModel? value)
    {
        HasActiveTab = value is not null;
        IsEmpty = Tabs.Count == 0;
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    private async Task<RepoTabViewModel?> OpenTabInternalAsync(string path)
    {
        var fullPath = TryGetFullPath(path);
        try
        {
            var existing = Tabs.FirstOrDefault(tab => PathsEqual(tab.RepoPath, fullPath));
            if (existing is not null)
            {
                return existing;
            }

            var runner = await GetRunnerAsync();
            var session = await RepoSession.OpenAsync(runner, fullPath);
            var tab = new RepoTabViewModel(session)
            {
                WorktreeActiveThresholdMinutes = WorktreeActiveThresholdMinutes,
            };
            tab.SearchStatusChanged += text =>
            {
                if (ReferenceEquals(ActiveTab, tab))
                {
                    StatusMessage = string.IsNullOrEmpty(text) ? DefaultStatusMessage : text;
                }
            };
            tab.HistoryColumns.GraphWidth = new GridLength(HistoryGraphColumnWidth);
            tab.HistoryColumns.AuthorWidth = new GridLength(HistoryAuthorColumnWidth);
            tab.HistoryColumns.DateWidth = new GridLength(HistoryDateColumnWidth);
            tab.HistoryColumns.CommitWidth = new GridLength(HistoryCommitColumnWidth);
            var insertIndex = Tabs.Count;
            for (var i = 0; i < Tabs.Count; i++)
            {
                if (PathsEqual(Tabs[i].Session.CommonDir, session.CommonDir))
                {
                    insertIndex = i + 1;
                }
            }

            Tabs.Insert(Math.Min(insertIndex, Tabs.Count), tab);
            _ = tab.LoadHistoryAsync();
            _ = tab.PruneOldRewriteBackupsAsync();
            await RefreshTabInfoAsync(tab);
            StatusMessage = DefaultStatusMessage;
            return tab;
        }
        catch (GitException)
        {
            StatusMessage = $"Not a Git repository: {path}";
            return null;
        }
        catch (GitNotFoundException exception)
        {
            StatusMessage = exception.Message;
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or DirectoryNotFoundException)
        {
            StatusMessage = $"Cannot open repository: {exception.Message}";
            return null;
        }
    }

    private async Task<GitRunner> GetRunnerAsync()
    {
        if (_gitRunner is not null)
        {
            return _gitRunner;
        }

        var location = await new GitLocator().LocateAsync();
        _gitRunner = new GitRunner(location.ExecutablePath);
        return _gitRunner;
    }

    private static Task RefreshTabInfoAsync(RepoTabViewModel tab) => tab.RefreshInfoAsync();

    public async Task<string?> CreateBranchAsync(
        RepoTabViewModel tab,
        string branchName,
        bool checkout,
        string? startPoint)
    {
        try
        {
            var operations = new BranchOps(tab.Session.Runner);
            await operations.CreateAsync(tab.RepoPath, branchName, startPoint);
            if (checkout)
            {
                await operations.CheckoutAsync(tab.RepoPath, branchName);
            }

            await RefreshTabInfoAsync(tab);
            tab.CancelHistoryLoad();
            _ = tab.LoadHistoryAsync();
            StatusMessage = DefaultStatusMessage;
            return null;
        }
        catch (GitException exception)
        {
            var error = exception.StandardError.Trim();
            return error.Length > 0 ? error : exception.Message;
        }
    }

    public async Task<string?> CheckoutBranchAsync(RepoTabViewModel tab, string branchName)
    {
        try
        {
            var operations = new BranchOps(tab.Session.Runner);
            await operations.CheckoutAsync(tab.RepoPath, branchName);
            await RefreshTabInfoAsync(tab);
            tab.CancelHistoryLoad();
            _ = tab.LoadHistoryAsync();
            StatusMessage = DefaultStatusMessage;
            return null;
        }
        catch (GitException exception)
        {
            var error = exception.StandardError.Trim();
            return error.Length > 0 ? error : exception.Message;
        }
    }

    private void AddRecent(string path)
    {
        var existing = RecentRepositories.FirstOrDefault(item => PathsEqual(item, path));
        if (existing is not null)
        {
            RecentRepositories.Remove(existing);
        }

        RecentRepositories.Insert(0, path);
        while (RecentRepositories.Count > 10)
        {
            RecentRepositories.RemoveAt(RecentRepositories.Count - 1);
        }

        UpdateRecentState();
    }

    private void UpdateState()
    {
        HasActiveTab = ActiveTab is not null;
        IsEmpty = Tabs.Count == 0;
        UpdateRecentState();
    }

    private void UpdateRecentState()
    {
        HasRecent = RecentRepositories.Count > 0;
        HasNoRecent = !HasRecent;
    }

    private void SaveSettings()
    {
        try
        {
            var settings = new Settings
            {
                OpenRepositories = Tabs.Select(tab => tab.RepoPath).ToList(),
                ActiveRepository = ActiveTab?.RepoPath,
                RecentRepositories = RecentRepositories.ToList(),
                Window = new()
                {
                    X = WindowX,
                    Y = WindowY,
                    Width = WindowWidth,
                    Height = WindowHeight,
                    Maximized = WindowMaximized,
                },
                Layout = new()
                {
                    Mode = Layout,
                    HistoryHeight = HistoryHeight,
                    FilesWidth = FilesWidth,
                    RightDetailsWidth = RightDetailsWidth,
                    RightFilesHeight = RightFilesHeight,
                    OffFilesWidth = OffFilesWidth,
                    ChangesListWidth = ChangesListWidth,
                    HistoryColumns = new()
                    {
                        Graph = HistoryGraphColumnWidth,
                        Author = HistoryAuthorColumnWidth,
                        Date = HistoryDateColumnWidth,
                        Commit = HistoryCommitColumnWidth,
                    },
                },
                Sidebar = new()
                {
                    Mode = SidebarMode,
                    Width = SidebarWidth,
                    ScrollOffset = SidebarScrollOffset,
                    Sections = new()
                    {
                        WorkingCopy = SidebarWorkingCopyExpanded,
                        Branches = SidebarBranchesExpanded,
                        Worktrees = SidebarWorktreesExpanded,
                        Remotes = SidebarRemotesExpanded,
                        Tags = SidebarTagsExpanded,
                        Stash = SidebarStashExpanded,
                        Submodules = SidebarSubmodulesExpanded,
                    },
                },
                Ui = new()
                {
                    Theme = Theme,
                    ShowFullOutput = ShowFullOutput,
                },
                Fetch = new()
                {
                    FromAllRemotes = FetchFromAllRemotes,
                    Prune = FetchPrune,
                    AllTags = FetchAllTags,
                    OverwriteTags = FetchOverwriteTags,
                },
                Pull = new()
                {
                    Remote = PullRemote,
                    CommitMerged = PullCommitMerged,
                    IncludeMessages = PullIncludeMessages,
                    NoFastForward = PullNoFastForward,
                    Rebase = PullRebase,
                },
                Push = new()
                {
                    Remote = PushRemote,
                    Track = PushTrack,
                    AllTags = PushAllTags,
                    Force = PushForce,
                },
                Worktree = new()
                {
                    ActiveThresholdMinutes = WorktreeActiveThresholdMinutes,
                },
            };
            _settingsStore.Save(settings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Failed to save settings: {exception.Message}";
        }
    }

    private static string TryGetFullPath(string path)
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

    private static string NormalizeTheme(string? theme) => theme switch
    {
        "Light" => "Light",
        "Dark" => "Dark",
        _ => "System",
    };

    private static string NormalizeSidebarMode(string? mode) => mode switch
    {
        "Collapsed" => "Collapsed",
        "AutoHide" => "AutoHide",
        _ => "Pinned",
    };

    private static string NormalizeLayout(string? layout) => layout switch
    {
        "Right" => "Right",
        "Off" => "Off",
        _ => "Bottom",
    };

    private static bool PathsEqual(string first, string second) => string.Equals(
        TryGetFullPath(first),
        TryGetFullPath(second),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
