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
            Layout = NormalizeLayout(settings.Layout);
            SidebarMode = NormalizeSidebarMode(settings.SidebarMode);
            SidebarWorkingCopyExpanded = settings.SidebarWorkingCopyExpanded;
            SidebarBranchesExpanded = settings.SidebarBranchesExpanded;
            SidebarWorktreesExpanded = settings.SidebarWorktreesExpanded;
            SidebarRemotesExpanded = settings.SidebarRemotesExpanded;
            SidebarTagsExpanded = settings.SidebarTagsExpanded;
            SidebarStashExpanded = settings.SidebarStashExpanded;
            SidebarSubmodulesExpanded = settings.SidebarSubmodulesExpanded;
            SidebarScrollOffset = settings.SidebarScrollOffset is > 0 and < 100000 ? settings.SidebarScrollOffset : 0;
            Theme = NormalizeTheme(settings.Theme);
            ThemeStatus = $"Theme: {Theme}";
            SidebarWidth = settings.SidebarWidth > 80 ? settings.SidebarWidth : 260;
            HistoryHeight = settings.HistoryHeight > 80 ? settings.HistoryHeight : 220;
            FilesWidth = settings.FilesWidth > 80 ? settings.FilesWidth : 320;
            RightDetailsWidth = settings.RightDetailsWidth > 120 ? settings.RightDetailsWidth : 380;
            RightFilesHeight = settings.RightFilesHeight > 60 ? settings.RightFilesHeight : 170;
            ChangesListWidth = settings.ChangesListWidth > 200 ? settings.ChangesListWidth : 380;
            HistoryGraphColumnWidth = settings.HistoryGraphWidth > 40 ? settings.HistoryGraphWidth : 120;
            HistoryAuthorColumnWidth = settings.HistoryAuthorWidth > 40 ? settings.HistoryAuthorWidth : 180;
            HistoryDateColumnWidth = settings.HistoryDateWidth > 40 ? settings.HistoryDateWidth : 140;
            HistoryCommitColumnWidth = settings.HistoryCommitWidth > 40 ? settings.HistoryCommitWidth : 80;
            WindowX = settings.WindowX;
            WindowY = settings.WindowY;
            WindowWidth = settings.WindowWidth is > 200 and < 100000 ? settings.WindowWidth : null;
            WindowHeight = settings.WindowHeight is > 150 and < 100000 ? settings.WindowHeight : null;
            WindowMaximized = settings.WindowMaximized;
            FetchFromAllRemotes = settings.FetchFromAllRemotes;
            FetchPrune = settings.FetchPrune;
            FetchAllTags = settings.FetchAllTags;
            FetchOverwriteTags = settings.FetchOverwriteTags;
            PullRemote = settings.PullRemote;
            PullCommitMerged = settings.PullCommitMerged;
            PullIncludeMessages = settings.PullIncludeMessages;
            PullNoFastForward = settings.PullNoFastForward;
            PullRebase = settings.PullRebase;
            PushRemote = settings.PushRemote;
            PushTrack = settings.PushTrack;
            PushAllTags = settings.PushAllTags;
            PushForce = settings.PushForce;
            ShowFullOutput = settings.ShowFullOutput;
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
        double changesListWidth)
    {
        SidebarWidth = Math.Max(120, sidebarWidth);
        HistoryHeight = Math.Max(80, historyHeight);
        FilesWidth = Math.Max(120, filesWidth);
        RightDetailsWidth = Math.Max(180, rightDetailsWidth);
        RightFilesHeight = Math.Max(80, rightFilesHeight);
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
        if (!Tabs.Remove(tab))
        {
            return;
        }

        tab.CancelHistoryLoad();
        tab.DisposeWatcher();

        if (ReferenceEquals(ActiveTab, tab))
        {
            ActiveTab = Tabs.FirstOrDefault();
        }

        UpdateState();
        SaveSettings();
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
            var tab = new RepoTabViewModel(session);
            tab.HistoryColumns.GraphWidth = new GridLength(HistoryGraphColumnWidth);
            tab.HistoryColumns.AuthorWidth = new GridLength(HistoryAuthorColumnWidth);
            tab.HistoryColumns.DateWidth = new GridLength(HistoryDateColumnWidth);
            tab.HistoryColumns.CommitWidth = new GridLength(HistoryCommitColumnWidth);
            Tabs.Add(tab);
            _ = tab.LoadHistoryAsync();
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
                Layout = Layout,
                SidebarMode = SidebarMode,
                SidebarWorkingCopyExpanded = SidebarWorkingCopyExpanded,
                SidebarBranchesExpanded = SidebarBranchesExpanded,
                SidebarWorktreesExpanded = SidebarWorktreesExpanded,
                SidebarRemotesExpanded = SidebarRemotesExpanded,
                SidebarTagsExpanded = SidebarTagsExpanded,
                SidebarStashExpanded = SidebarStashExpanded,
                SidebarSubmodulesExpanded = SidebarSubmodulesExpanded,
                SidebarScrollOffset = SidebarScrollOffset,
                Theme = Theme,
                SidebarWidth = SidebarWidth,
                HistoryHeight = HistoryHeight,
                FilesWidth = FilesWidth,
                RightDetailsWidth = RightDetailsWidth,
                RightFilesHeight = RightFilesHeight,
                ChangesListWidth = ChangesListWidth,
                HistoryGraphWidth = HistoryGraphColumnWidth,
                HistoryAuthorWidth = HistoryAuthorColumnWidth,
                HistoryDateWidth = HistoryDateColumnWidth,
                HistoryCommitWidth = HistoryCommitColumnWidth,
                WindowX = WindowX,
                WindowY = WindowY,
                WindowWidth = WindowWidth,
                WindowHeight = WindowHeight,
                WindowMaximized = WindowMaximized,
                FetchFromAllRemotes = FetchFromAllRemotes,
                FetchPrune = FetchPrune,
                FetchAllTags = FetchAllTags,
                FetchOverwriteTags = FetchOverwriteTags,
                PullRemote = PullRemote,
                PullCommitMerged = PullCommitMerged,
                PullIncludeMessages = PullIncludeMessages,
                PullNoFastForward = PullNoFastForward,
                PullRebase = PullRebase,
                PushRemote = PushRemote,
                PushTrack = PushTrack,
                PushAllTags = PushAllTags,
                PushForce = PushForce,
                ShowFullOutput = ShowFullOutput,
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
        first,
        second,
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
