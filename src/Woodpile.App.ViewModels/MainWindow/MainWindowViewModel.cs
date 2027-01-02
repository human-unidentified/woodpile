using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using CommunityToolkit.Mvvm.ComponentModel;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.ViewModels.Flows;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Git.Search;
using Woodpile.Platform.Logging;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;
using Woodpile.Platform.Text;
using Woodpile.Platform.Tools;

namespace Woodpile.App.ViewModels;

[SuppressMessage("Design", "CA1001", Justification = "It lives as long as the app, and a status read can release the semaphore after the window closed.")]
public partial class MainWindowViewModel : ViewModelBase
{
    private const string DefaultStatusMessage = "";

    private const int MaxCommandLogItems = 200;
    internal const int MaxRecentRepositories = 50;

    private readonly SettingsStore _settingsStore;
    private readonly FileLog? _fileLog;
    private readonly IPlatformShell _platformShell;
    private readonly IDialogs _dialogs;
    private readonly OpenedCopyStore _openedCopies;
    private FileActionsFlow? _fileActions;
    private readonly IUiDispatcher _ui;
    private readonly SyntaxService _syntax;
    private readonly Func<string, string?> _toHexColor;
    private readonly string _cacheDirectory;
    private readonly Dictionary<string, SemaphoreSlim> _mutatingGates = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly PathIndexBuildCoordinator _pathIndexCoordinator = new();
    private readonly AutoFetchCoordinator _autoFetchCoordinator = new();
    // Shared by all tabs: when the user comes back, each tab can have many changed worktrees.
    private readonly SemaphoreSlim _worktreeStatusSlots = new(4, 4);
    private readonly List<CommandLogItem> _allCommands = [];
    private readonly object _commandLogGate = new();
    private readonly List<CommandLogEntry> _pendingCommands = [];
    private readonly IUiTimer _commandLogTimer;
    private int _commandLogFlushQueued;
    private readonly AskPass? _askPass;
    private GitRunner? _gitRunner;
    private bool _suppressSave;
    private bool _closeQuestionTurnedOff;
    private bool _closeTabQuestionTurnedOff;
    // True from the start: the window can close, and save, before the first tab opens.
    private bool _isRestoringTabs = true;
    private readonly SettingsSaveGate _saveGate = new();
    private Settings? _loadedSettings;
    private bool _isLoaded;
    private Dictionary<string, Settings.RepositorySettings> _repositorySettings = new();
    private RepoTabViewModel? _activeProgressTab;
    private readonly Dictionary<RepoTabViewModel, TransientStatus> _transientStatuses = [];
    private readonly Dictionary<RepoTabViewModel, string> _keptStatusMessages = [];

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
    private bool _hasFailedRepositories;

    [ObservableProperty]
    private string _statusMessage = DefaultStatusMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSidebarPinned))]
    [NotifyPropertyChangedFor(nameof(IsSidebarCollapsed))]
    [NotifyPropertyChangedFor(nameof(IsSidebarAutoHide))]
    private SidebarMode _sidebarMode = SidebarMode.Pinned;

    [ObservableProperty]
    private bool _sidebarWorkingCopyExpanded = Settings.SidebarSettings.SidebarSectionSettings.DefaultWorkingCopy;

    [ObservableProperty]
    private bool _sidebarBranchesExpanded = Settings.SidebarSettings.SidebarSectionSettings.DefaultBranches;

    [ObservableProperty]
    private bool _sidebarWorktreesExpanded = Settings.SidebarSettings.SidebarSectionSettings.DefaultWorktrees;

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

    public LayoutMode Layout
    {
        get => LayoutModeText.Parse(SettingsModel.Layout.Mode);
        set
        {
            var layout = SettingsModel.Layout;
            if (SetProperty(LayoutModeText.Parse(layout.Mode), value, layout, static (settings, mode) => settings.Mode = LayoutModeText.ToSetting(mode)))
            {
                OnPropertyChanged(nameof(IsLayoutBottom));
                OnPropertyChanged(nameof(IsLayoutRight));
                OnPropertyChanged(nameof(IsLayoutOff));
                if (!_suppressSave)
                {
                    SaveSettings();
                }
            }
        }
    }

    public bool IsLayoutBottom => Layout == LayoutMode.Bottom;

    public bool IsLayoutRight => Layout == LayoutMode.Right;

    public bool IsLayoutOff => Layout == LayoutMode.Off;

    public bool IsSidebarPinned => SidebarMode == SidebarMode.Pinned;

    public bool IsSidebarCollapsed => SidebarMode == SidebarMode.Collapsed;

    public bool IsSidebarAutoHide => SidebarMode == SidebarMode.AutoHide;

    public bool CanRunCommands => ActiveTab is { Progress.IsVisible: false };

    public bool CanRebaseInteractively => CanRunCommands && ActiveTab?.HasOperationBanner == false;

    public bool CanStageAll => CanRunCommands && ActiveTab?.HasUnstagedChanges == true;

    public bool CanDiscard => ActiveTab is { Progress.IsVisible: false, HasChanges: true } tab && !IsDiscardAllBlocked(tab);

    public string DiscardToolTip =>
        ActiveTab is not { HasChanges: true } tab ? "Nothing to discard"
        : IsDiscardAllBlocked(tab) ? DisabledActionRules.DiscardAllWithoutCommitsReason
        : "Discard changes";

    // Without a selection the button discards all, and git needs a commit for that.
    private static bool IsDiscardAllBlocked(RepoTabViewModel tab) =>
        tab.HasNoCommits && !(tab.IsChangesView && tab.HasSelectedChange);

    public bool IsProgressVisible => ActiveTab?.Progress.IsVisible == true;

    public bool HasChangesBadge => ActiveTab?.HasChanges == true;

    public bool HasAheadBadge => ActiveTab?.HasAhead == true;

    public bool HasBehindBadge => ActiveTab?.HasBehind == true;

    public bool IsChangesOverlayVisible => ActiveTab?.IsChangesView == true;

    public bool IsFileHistoryOverlayVisible => ActiveTab?.IsFileHistoryView == true;

    public bool IsBlameOverlayVisible => ActiveTab?.IsBlameView == true;

    /// <summary>No diff waits for syntax colors, for tests.</summary>
    internal bool IsSyntaxIdle => _syntax.IsIdle;

    internal RepoBrowserDependencies CreateBrowserDependencies(Func<Task>? optimizeAsync = null) =>
        new(
            _ui,
            _syntax,
            Diff,
            optimizeAsync,
            BrowserHistoryFirstParent,
            SaveBrowserHistoryFirstParent,
            FileActions,
            EditorCommand);

    internal RepoBrowserDependencies CreateBrowserDependencies(
        Func<Task>? optimizeAsync,
        IDialogs browserDialogs,
        Action<string> reportStatus) =>
        new(
            _ui,
            _syntax,
            Diff,
            optimizeAsync,
            BrowserHistoryFirstParent,
            SaveBrowserHistoryFirstParent,
            CreateFileActions(browserDialogs, reportStatus),
            EditorCommand,
            reportStatus);

    internal BranchCompareViewModel CreateBranchCompareViewModel(
        RepoTabViewModel tab,
        string currentLabel,
        string currentSha,
        string selectedLabel,
        string selectedSha) =>
        new(
            tab.Session,
            _ui,
            _syntax,
            _fileLog,
            Diff,
            currentLabel,
            currentSha,
            selectedLabel,
            selectedSha,
            () => FilesAsTree);

    internal CommitWindowViewModel CreateCommitWindowViewModel(RepoTabViewModel tab, HistoryRow commit) =>
        new(tab, commit, Diff, _syntax, _ui, _fileLog);

    internal InteractiveRebaseViewModel CreateInteractiveRebaseViewModel(RepoTabViewModel tab, RebaseRange range) =>
        new(tab, range, Diff, _syntax, _ui, _fileLog, () => new CommitMessageDialogRequest(
            "Edit message", string.Empty, CommitGuideColumn, ShowCommitGuide, Diff.Font, RebaseTodoWriter.ValidateMessage));

    internal FileActionsFlow CreateFileActions(IDialogs dialogs, Action<string>? reportStatus) =>
        new(
            dialogs,
            _platformShell,
            _openedCopies,
            logCritical: LogCritical,
            reportStatus: reportStatus);

    // The overlays leave the diff under them on screen for Avalonia, but nobody sees it.
    public bool IsHistoryDiffCovered => IsChangesOverlayVisible || IsFileHistoryOverlayVisible || IsBlameOverlayVisible;

    public bool IsChangesDiffCovered => IsFileHistoryOverlayVisible || IsBlameOverlayVisible;

    public bool IsThemeSystem => Theme == "System";

    public bool IsThemeLight => Theme == "Light";

    public bool IsThemeDark => Theme == "Dark";

    [ObservableProperty]
    private double _sidebarWidth = Settings.SidebarSettings.DefaultWidth;

    public double HistoryHeight
    {
        get => SettingsModel.Layout.HistoryHeight;
        set => SetProperty(HistoryHeight, value, SettingsModel.Layout, static (layout, height) => layout.HistoryHeight = height);
    }

    public double FilesWidth
    {
        get => SettingsModel.Layout.FilesWidth;
        set => SetProperty(FilesWidth, value, SettingsModel.Layout, static (layout, width) => layout.FilesWidth = width);
    }

    public double RightDetailsWidth
    {
        get => SettingsModel.Layout.RightDetailsWidth;
        set => SetProperty(RightDetailsWidth, value, SettingsModel.Layout, static (layout, width) => layout.RightDetailsWidth = width);
    }

    public double RightFilesHeight
    {
        get => SettingsModel.Layout.RightFilesHeight;
        set => SetProperty(RightFilesHeight, value, SettingsModel.Layout, static (layout, height) => layout.RightFilesHeight = height);
    }

    public double OffFilesWidth
    {
        get => SettingsModel.Layout.OffFilesWidth;
        set => SetProperty(OffFilesWidth, value, SettingsModel.Layout, static (layout, width) => layout.OffFilesWidth = width);
    }

    public double ChangesListWidth
    {
        get => SettingsModel.Layout.ChangesListWidth;
        set => SetProperty(ChangesListWidth, value, SettingsModel.Layout, static (layout, width) => layout.ChangesListWidth = width);
    }

    /// <summary>The height of the commit header above the file list. 0 is automatic.</summary>
    public double CommitHeaderHeight
    {
        get => SettingsModel.Layout.CommitHeaderHeight;
        set => SetProperty(CommitHeaderHeight, value, SettingsModel.Layout, static (layout, height) => layout.CommitHeaderHeight = height);
    }

    public double HistoryGraphColumnWidth => SettingsModel.Layout.HistoryColumns.Graph;

    public double HistoryAuthorColumnWidth
    {
        get => SettingsModel.Layout.HistoryColumns.Author;
        private set => SetProperty(HistoryAuthorColumnWidth, value, SettingsModel.Layout.HistoryColumns, static (columns, width) => columns.Author = width);
    }

    public double HistoryDateColumnWidth
    {
        get => SettingsModel.Layout.HistoryColumns.Date;
        private set => SetProperty(HistoryDateColumnWidth, value, SettingsModel.Layout.HistoryColumns, static (columns, width) => columns.Date = width);
    }

    public double HistoryCommitColumnWidth
    {
        get => SettingsModel.Layout.HistoryColumns.Commit;
        private set => SetProperty(HistoryCommitColumnWidth, value, SettingsModel.Layout.HistoryColumns, static (columns, width) => columns.Commit = width);
    }

    public int? WindowX { get; private set; }

    public int? WindowY { get; private set; }

    public double? WindowWidth { get; private set; }

    public double? WindowHeight { get; private set; }

    public bool WindowMaximized { get; private set; }

    public BrowserWindowState BrowserWindow { get; private set; } = BrowserWindowState.Default;

    public CommitWindowState CommitWindow { get; private set; } = CommitWindowState.Default;

    public bool FetchFromAllRemotes
    {
        get => SettingsModel.Fetch.FromAllRemotes;
        set
        {
            var fetch = SettingsModel.Fetch;
            if (SetProperty(fetch.FromAllRemotes, value, fetch, static (settings, all) => settings.FromAllRemotes = all)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public bool FetchPrune
    {
        get => SettingsModel.Fetch.Prune;
        set
        {
            var fetch = SettingsModel.Fetch;
            if (SetProperty(fetch.Prune, value, fetch, static (settings, prune) => settings.Prune = prune)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public bool FetchAllTags
    {
        get => SettingsModel.Fetch.AllTags;
        set
        {
            var fetch = SettingsModel.Fetch;
            if (SetProperty(fetch.AllTags, value, fetch, static (settings, all) => settings.AllTags = all)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public bool FetchOverwriteTags
    {
        get => SettingsModel.Fetch.OverwriteTags;
        set
        {
            var fetch = SettingsModel.Fetch;
            if (SetProperty(fetch.OverwriteTags, value, fetch, static (settings, overwrite) => settings.OverwriteTags = overwrite)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public string PullRemote
    {
        get => SettingsModel.Pull.Remote;
        set
        {
            var pull = SettingsModel.Pull;
            if (SetProperty(pull.Remote, value, pull, static (settings, remote) => settings.Remote = remote)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public bool PullCommitMerged
    {
        get => SettingsModel.Pull.CommitMerged;
        set
        {
            var pull = SettingsModel.Pull;
            if (SetProperty(pull.CommitMerged, value, pull, static (settings, merge) => settings.CommitMerged = merge)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public bool PullIncludeMessages
    {
        get => SettingsModel.Pull.IncludeMessages;
        set
        {
            var pull = SettingsModel.Pull;
            if (SetProperty(pull.IncludeMessages, value, pull, static (settings, include) => settings.IncludeMessages = include)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public bool PullNoFastForward
    {
        get => SettingsModel.Pull.NoFastForward;
        set
        {
            var pull = SettingsModel.Pull;
            if (SetProperty(pull.NoFastForward, value, pull, static (settings, fastForwardOnly) => settings.NoFastForward = fastForwardOnly)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public bool PullRebase
    {
        get => SettingsModel.Pull.Rebase;
        set
        {
            var pull = SettingsModel.Pull;
            if (SetProperty(pull.Rebase, value, pull, static (settings, rebase) => settings.Rebase = rebase)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public string PushRemote
    {
        get => SettingsModel.Push.Remote;
        set
        {
            var push = SettingsModel.Push;
            if (SetProperty(push.Remote, value, push, static (settings, remote) => settings.Remote = remote)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public bool PushTrack
    {
        get => SettingsModel.Push.Track;
        set
        {
            var push = SettingsModel.Push;
            if (SetProperty(push.Track, value, push, static (settings, track) => settings.Track = track)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public bool PushAllTags
    {
        get => SettingsModel.Push.AllTags;
        set
        {
            var push = SettingsModel.Push;
            if (SetProperty(push.AllTags, value, push, static (settings, allTags) => settings.AllTags = allTags)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public bool ShowFullOutput
    {
        get => SettingsModel.Ui.ShowFullOutput;
        set
        {
            var ui = SettingsModel.Ui;
            if (SetProperty(ui.ShowFullOutput, value, ui, static (settings, show) => settings.ShowFullOutput = show)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public bool ShowCommitGuide
    {
        get => SettingsModel.Commit.ShowColumnGuide;
        set
        {
            var commit = SettingsModel.Commit;
            if (SetProperty(commit.ShowColumnGuide, value, commit, static (settings, show) => settings.ShowColumnGuide = show)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public int CommitGuideColumn
    {
        get => SettingsModel.Commit.GuideColumn;
        set
        {
            var commit = SettingsModel.Commit;
            if (SetProperty(commit.GuideColumn, value, commit, static (settings, column) => settings.GuideColumn = column))
            {
                foreach (var tab in Tabs)
                {
                    tab.SubjectLimit = value;
                }

                if (!_suppressSave)
                {
                    SaveSettings();
                }
            }
        }
    }

    public bool PushAfterCommit
    {
        get => SettingsModel.Commit.PushAfterCommit;
        set
        {
            var commit = SettingsModel.Commit;
            if (SetProperty(commit.PushAfterCommit, value, commit, static (settings, push) => settings.PushAfterCommit = push)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public int WorktreeActiveThresholdMinutes { get; private set; } = Settings.WorktreeSettings.DefaultActiveThresholdMinutes;

    public string GitPath { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OpenInEditorLabel))]
    private string _editorCommand = Settings.GeneralSettings.DefaultEditorCommand;

    public string FileManagerLabel => PlatformText.FileManager;

    public string OpenInFolderLabel => PlatformText.OpenInFolder;

    public string OpenInFolderMenuHeader => PlatformText.OpenInFolderMenuHeader;

    public string OpenInEditorLabel => PlatformText.OpenInEditor(EditorCommand);

    public string TerminalCommand { get; set; } = string.Empty;

    public int AutoFetchMinutes { get; set; } = Settings.GeneralSettings.DefaultAutoFetchMinutes;

    public SnapshotPreferences Snapshots { get; private set; } = SnapshotPreferences.Default;

    public bool ConfirmClose { get; private set; } = Settings.GeneralSettings.DefaultConfirmClose;

    public bool ConfirmCloseTab { get; private set; } = Settings.GeneralSettings.DefaultConfirmCloseTab;

    public string Theme
    {
        get => SettingsModel.Ui.Theme;
        set
        {
            var ui = SettingsModel.Ui;
            if (SetProperty(ui.Theme, value, ui, static (settings, theme) => settings.Theme = theme))
            {
                OnPropertyChanged(nameof(IsThemeSystem));
                OnPropertyChanged(nameof(IsThemeLight));
                OnPropertyChanged(nameof(IsThemeDark));
                if (!_suppressSave)
                {
                    SaveSettings();
                }
            }
        }
    }

    public string Accent
    {
        get => SettingsModel.Ui.Accent;
        private set
        {
            var ui = SettingsModel.Ui;
            if (SetProperty(ui.Accent, value, ui, static (settings, accent) => settings.Accent = accent)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public FontSelection UiFontSelection
    {
        get
        {
            var ui = SettingsModel.Ui;
            return new FontSelection(ui.UiFontFamily, ui.UiFontSize, FontSelection.ParseWeight(ui.UiFontWeight));
        }
        private set
        {
            var ui = SettingsModel.Ui;
            if (SetProperty(UiFontSelection, value, ui, static (settings, font) =>
                {
                    settings.UiFontFamily = font.Family;
                    settings.UiFontSize = font.Size;
                    settings.UiFontWeight = font.Weight.ToString();
                })
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public DiffDisplayViewModel Diff { get; }

    public bool BranchesAsTree
    {
        get => SettingsModel.Ui.BranchesAsTree;
        set
        {
            var ui = SettingsModel.Ui;
            if (SetProperty(ui.BranchesAsTree, value, ui, static (settings, tree) => settings.BranchesAsTree = tree))
            {
                foreach (var tab in Tabs)
                {
                    tab.BranchesAsTree = value;
                }

                OnPropertyChanged(nameof(BranchesAsTreeToggleTip));
                if (!_suppressSave)
                {
                    SaveSettings();
                }
            }
        }
    }

    public string BranchesAsTreeToggleTip => BranchTreeToggle.Tooltip(BranchesAsTree);

    public bool FilesAsTree
    {
        get => SettingsModel.Ui.FilesAsTree;
        set
        {
            var ui = SettingsModel.Ui;
            if (SetProperty(ui.FilesAsTree, value, ui, static (settings, tree) => settings.FilesAsTree = tree))
            {
                foreach (var tab in Tabs)
                {
                    tab.FilesAsTree = value;
                }

                OnPropertyChanged(nameof(FilesAsTreeToggleTip));
                if (!_suppressSave)
                {
                    SaveSettings();
                }
            }
        }
    }

    public string FilesAsTreeToggleTip => FileTreeToggle.Tooltip(FilesAsTree);

    public bool HighlightRows
    {
        get => SettingsModel.Ui.HighlightRows;
        private set
        {
            var ui = SettingsModel.Ui;
            if (SetProperty(ui.HighlightRows, value, ui, static (settings, highlight) => settings.HighlightRows = highlight)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    public SyntaxPreferences Syntax
    {
        get
        {
            var ui = SettingsModel.Ui;
            return new SyntaxPreferences(ui.HighlightSyntax, ui.SyntaxMaxFileMegabytes, ui.SyntaxThemeLight, ui.SyntaxThemeDark);
        }
        private set
        {
            var ui = SettingsModel.Ui;
            if (SetProperty(Syntax, value, ui, static (settings, syntax) => syntax.WriteTo(settings)))
            {
                _syntax.Use(value);
                if (!_suppressSave)
                {
                    SaveSettings();
                }
            }
        }
    }

    private void UseSyntax(SyntaxPreferences preferences) => Syntax = preferences.Normalize();

    [ObservableProperty]
    private bool _isInBackground;

    [ObservableProperty]
    private bool _isMinimized;

    partial void OnIsInBackgroundChanged(bool value) => UpdateRefreshModes();

    partial void OnIsMinimizedChanged(bool value) => UpdateRefreshModes();

    private void UpdateRefreshModes()
    {
        foreach (var tab in Tabs.OrderByDescending(tab => ReferenceEquals(tab, ActiveTab)))
        {
            tab.SetRefreshMode(RefreshModeOf(tab));
        }
    }

    private RefreshMode RefreshModeOf(RepoTabViewModel tab) =>
        RefreshModeRule.For(ReferenceEquals(tab, ActiveTab), IsInBackground, IsMinimized);

    public string WorktreePathTemplate { get; private set; } = Settings.WorktreeSettings.DefaultPathTemplate;

    public bool WorktreeInitSubmodules { get; private set; } = Settings.WorktreeSettings.DefaultInitSubmodules;

    public bool WorktreeOpenInVsCode { get; private set; }

    public ExternalToolChoice DiffTool { get; private set; } = ExternalToolChoice.None;

    public ExternalToolChoice MergeTool { get; private set; } = ExternalToolChoice.None;

    [ObservableProperty]
    private bool _isCommandLogVisible;

    [ObservableProperty]
    private bool _commandLogErrorsOnly;

    [ObservableProperty]
    private CommandLogItem? _selectedCommand;

    [ObservableProperty]
    private string _commandLogButtonText = "Commands";

    public ObservableCollection<CommandLogItem> CommandLogItems { get; } = [];

    public MainWindowViewModel(
        SettingsStore settingsStore,
        FileLog? fileLog,
        IPlatformShell platformShell,
        IUiDispatcher ui,
        IDialogs dialogs,
        string cacheDirectory,
        Func<string, string?> toHexColor,
        AskPass? askPass = null)
    {
        _toHexColor = toHexColor;
        _askPass = askPass;
        _settingsStore = settingsStore;
        _fileLog = fileLog;
        _platformShell = platformShell;
        _dialogs = dialogs;
        _openedCopies = new OpenedCopyStore(cacheDirectory);
        _ui = ui;
        _syntax = new SyntaxService(ui, SyntaxLoader.Create(WarnSyntax), WarnSyntax);
        _cacheDirectory = cacheDirectory;
        _commandLogTimer = ui.CreateTimer(TimeSpan.FromMilliseconds(100), FlushPendingCommands);
        if (_fileLog is not null)
        {
            _fileLog.CommandLogged += OnGitCommandLogged;
        }

        Diff = new DiffDisplayViewModel(() => SettingsModel.Ui);
        Diff.PropertyChanged += OnDiffPropertyChanged;
        Operations = new OperationRunner(this, dialogs, LogCritical);
        Closing = new CloseFlow(this, Operations, dialogs, ui);
        Fetch = new FetchFlow(this, Operations, dialogs);
        Push = new PushFlow(this, Operations, dialogs);
        Commits = new CommitFlow(this, Operations, dialogs);
        Pull = new PullFlow(this, Operations, dialogs);
        Conflicts = new ConflictFlow(this, Operations, dialogs, LogCritical);
        Merge = new MergeFlow(this, Operations, dialogs);
        Branches = new BranchFlow(this, Operations, dialogs);
        Tags = new TagFlow(this, Operations, dialogs);
        Stashes = new StashFlow(this, Operations, dialogs);
        Rewrite = new RewriteFlow(this, Operations, dialogs, LogCritical);
        DiscardCopies = new DiscardCopyFlow(this, Operations, dialogs, platformShell);
        SnapshotList = new SnapshotFlow(this, Operations, dialogs, LogCritical);
        LostFound = new LostFoundFlow(this, Operations, dialogs, LogCritical);
        Worktree = new WorktreeFlow(this, Operations, dialogs, platformShell, LogCritical);
        BranchCompare = new BranchCompareFlow(this, dialogs, LogCritical);
        RecentFlow = new RecentRepositoriesFlow(this, dialogs);
        OpenFlow = new OpenRepositoryFlow(this, dialogs);
        Submodule = new SubmoduleFlow(Operations);
        UpdateAll = new UpdateAllFlow(this, Operations, dialogs);
    }

    public OperationRunner Operations { get; }

    public CloseFlow Closing { get; }

    public FetchFlow Fetch { get; }

    public PushFlow Push { get; }

    public CommitFlow Commits { get; }

    public PullFlow Pull { get; }

    public ConflictFlow Conflicts { get; }

    public MergeFlow Merge { get; }

    public BranchFlow Branches { get; }

    public TagFlow Tags { get; }

    public StashFlow Stashes { get; }

    public PushedRebases PushedRebases { get; } = new();

    public RewriteFlow Rewrite { get; }

    public DiscardCopyFlow DiscardCopies { get; }

    public SnapshotFlow SnapshotList { get; }

    public LostFoundFlow LostFound { get; }

    public WorktreeFlow Worktree { get; }

    public BranchCompareFlow BranchCompare { get; }

    public RecentRepositoriesFlow RecentFlow { get; }

    public OpenRepositoryFlow OpenFlow { get; }

    public SubmoduleFlow Submodule { get; }

    public UpdateAllFlow UpdateAll { get; }

    public FileActionsFlow FileActions =>
        _fileActions ??= CreateFileActions(_dialogs, text => StatusMessage = text);

    public ObservableCollection<RepoTabViewModel> Tabs { get; } = [];

    public ObservableCollection<RecentRepoItem> RecentRepositories { get; } = [];

    public ObservableCollection<FailedRepositoryItem> FailedRepositories { get; } = [];

    /// <summary>The start lists the repositories of the last session and does not open them.</summary>
    public bool OpensWithoutTabs { get; init; }

    /// <summary>The folder from the command line. It opens after the last session is restored, or null.</summary>
    public string? StartupFolder { get; init; }

    internal Func<string, FileAttributes> ReadAttributes { get; init; } = File.GetAttributes;

    internal Func<string, string?> ReadBranch { get; set; } = RecentBranchReader.Read;

    public bool IsAutoFetchRunning => _autoFetchCoordinator.IsAnyRunning;

    public Task StopAutoFetchAsync() => _autoFetchCoordinator.StopAllAsync();

    private void LogCritical(string context, Exception exception) =>
        _fileLog?.Error("app", $"{context}: {exception}");

    public void LogStartup(long elapsedMilliseconds) =>
        _fileLog?.Info("app", $"Startup: {elapsedMilliseconds} ms");

    partial void OnCommandLogErrorsOnlyChanged(bool value) => RefreshCommandLog();

    public void CloseCommandLog() => IsCommandLogVisible = false;

    public void ToggleCommandLog()
    {
        IsCommandLogVisible = !IsCommandLogVisible;
        if (IsCommandLogVisible)
        {
            RefreshCommandLog();
        }
    }

    /// <summary>Stops the command list. The log lives as long as the process, so it must not hold a closed window.</summary>
    public void StopCommandLog()
    {
        if (_fileLog is not null)
        {
            _fileLog.CommandLogged -= OnGitCommandLogged;
        }
    }

    private void OnGitCommandLogged(CommandLogEntry entry)
    {
        lock (_commandLogGate)
        {
            _pendingCommands.Add(entry);
        }

        if (Interlocked.Exchange(ref _commandLogFlushQueued, 1) == 0)
        {
            _ui.Post(StartCommandLogFlush);
        }
    }

    private void StartCommandLogFlush()
    {
        if (!_ui.CheckAccess())
        {
            _ui.Post(StartCommandLogFlush);
            return;
        }

        lock (_commandLogGate)
        {
            if (_pendingCommands.Count == 0)
            {
                Interlocked.Exchange(ref _commandLogFlushQueued, 0);
                return;
            }
        }

        if (!_commandLogTimer.IsEnabled)
        {
            _commandLogTimer.Start();
        }
    }

    private void FlushPendingCommands()
    {
        if (!_ui.CheckAccess())
        {
            _ui.Post(FlushPendingCommands);
            return;
        }

        List<CommandLogEntry> batch;
        lock (_commandLogGate)
        {
            if (_pendingCommands.Count == 0)
            {
                _commandLogTimer.Stop();
                Interlocked.Exchange(ref _commandLogFlushQueued, 0);
                return;
            }

            batch = [.. _pendingCommands];
            _pendingCommands.Clear();
        }

        foreach (var entry in batch)
        {
            var item = CommandLogItem.FromEntry(entry);
            _allCommands.Add(item);
            CommandLogItem? removed = null;
            if (_allCommands.Count > MaxCommandLogItems)
            {
                removed = _allCommands[0];
                _allCommands.RemoveAt(0);
            }

            if (IsCommandLogVisible)
            {
                if (removed is not null)
                {
                    RemoveVisibleCommand(removed);
                }

                if (MatchesCommandLogFilter(item))
                {
                    CommandLogItems.Insert(0, item);
                }
            }
        }

        UpdateCommandLogButtonText();
        lock (_commandLogGate)
        {
            if (_pendingCommands.Count == 0)
            {
                _commandLogTimer.Stop();
                Interlocked.Exchange(ref _commandLogFlushQueued, 0);
            }
        }
    }

    private void RemoveVisibleCommand(CommandLogItem item)
    {
        if (CommandLogItems.Count == 0 || !ReferenceEquals(CommandLogItems[^1], item))
        {
            return;
        }

        CommandLogItems.RemoveAt(CommandLogItems.Count - 1);
        if (ReferenceEquals(SelectedCommand, item))
        {
            SelectedCommand = null;
        }
    }

    private bool MatchesCommandLogFilter(CommandLogItem item) =>
        !CommandLogErrorsOnly || item.IsError;

    private void UpdateCommandLogButtonText() =>
        CommandLogButtonText = _allCommands.Count == 0
            ? "Commands"
            : $"Commands ({_allCommands.Count})";

    private void RefreshCommandLog()
    {
        if (!_ui.CheckAccess())
        {
            _ui.Post(RefreshCommandLog);
            return;
        }

        CommandLogItems.Clear();
        for (var i = _allCommands.Count - 1; i >= 0; i--)
        {
            var item = _allCommands[i];
            if (MatchesCommandLogFilter(item))
            {
                CommandLogItems.Add(item);
            }
        }

        UpdateCommandLogButtonText();
        if (SelectedCommand is not null && !CommandLogItems.Contains(SelectedCommand))
        {
            SelectedCommand = null;
        }
    }

    private Settings SettingsModel => _loadedSettings ??= new Settings();

    public void LoadPreferences()
    {
        if (_isLoaded)
        {
            return;
        }

        Settings settings;
        try
        {
            settings = _settingsStore.Load();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            settings = new Settings();
            StatusMessage = UiErrors.Failed(_fileLog, "Could not load the settings, so changes will not be saved. Check that the settings folder is readable.", exception);
        }

        _loadedSettings = settings;
        _isLoaded = true;
        _suppressSave = true;
        try
        {
            NormalizeLoadedSections(settings);
            _syntax.Use(Syntax);
            GitPath = settings.General.GitPath.Trim();
            EditorCommand = string.IsNullOrWhiteSpace(settings.General.EditorCommand) ? Settings.GeneralSettings.DefaultEditorCommand : settings.General.EditorCommand.Trim();
            TerminalCommand = settings.General.TerminalCommand.Trim();
            AutoFetchMinutes = Math.Clamp(settings.General.AutoFetchMinutes, 0, 1440);
            Snapshots = SnapshotPreferences.From(settings.Snapshots);
            ConfirmClose = settings.General.ConfirmClose;
            ConfirmCloseTab = settings.General.ConfirmCloseTab;
            SidebarMode = SidebarModeText.Parse(settings.Sidebar.Mode);
            SidebarWorkingCopyExpanded = settings.Sidebar.Sections.WorkingCopy;
            SidebarBranchesExpanded = settings.Sidebar.Sections.Branches;
            SidebarWorktreesExpanded = settings.Sidebar.Sections.Worktrees;
            SidebarRemotesExpanded = settings.Sidebar.Sections.Remotes;
            SidebarTagsExpanded = settings.Sidebar.Sections.Tags;
            SidebarStashExpanded = settings.Sidebar.Sections.Stash;
            SidebarSubmodulesExpanded = settings.Sidebar.Sections.Submodules;
            SidebarScrollOffset = settings.Sidebar.ScrollOffset is > 0 and < 100000 ? settings.Sidebar.ScrollOffset : 0;
            SidebarWidth = settings.Sidebar.Width > 0
                ? Math.Max(LayoutLimits.SidebarMinWidth, settings.Sidebar.Width)
                : Settings.SidebarSettings.DefaultWidth;
            WindowX = settings.Window.X;
            WindowY = settings.Window.Y;
            WindowWidth = settings.Window.Width is > 200 and < 100000 ? settings.Window.Width : null;
            WindowHeight = settings.Window.Height is > 150 and < 100000 ? settings.Window.Height : null;
            WindowMaximized = settings.Window.Maximized;
            var browserWindow = settings.BrowserWindow ?? new();
            BrowserWindow = new BrowserWindowState(
                browserWindow.X,
                browserWindow.Y,
                browserWindow.Width is > 200 and < 100000 ? browserWindow.Width : null,
                browserWindow.Height is > 150 and < 100000 ? browserWindow.Height : null,
                browserWindow.Maximized,
                BrowserTreeWidth);
            var commitWindow = settings.CommitWindow ?? new();
            CommitWindow = new CommitWindowState(
                commitWindow.X,
                commitWindow.Y,
                commitWindow.Width is > 200 and < 100000 ? commitWindow.Width : null,
                commitWindow.Height is > 150 and < 100000 ? commitWindow.Height : null,
                commitWindow.Maximized,
                settings.Ui.CommitWindowFilesWidth,
                settings.Ui.CommitWindowHeaderHeight);
            WorktreeActiveThresholdMinutes = settings.Worktree.ActiveThresholdMinutes is > 0 and <= 1440
                ? settings.Worktree.ActiveThresholdMinutes
                : Settings.WorktreeSettings.DefaultActiveThresholdMinutes;
            WorktreePathTemplate = string.IsNullOrWhiteSpace(settings.Worktree.PathTemplate)
                ? Settings.WorktreeSettings.DefaultPathTemplate
                : settings.Worktree.PathTemplate.Trim();
            WorktreeInitSubmodules = settings.Worktree.InitSubmodules;
            WorktreeOpenInVsCode = settings.Worktree.OpenInVsCode;
            DiffTool = new ExternalToolChoice(settings.ExternalTools.DiffTool.Trim(), settings.ExternalTools.DiffPath.Trim(), settings.ExternalTools.DiffArguments.Trim());
            MergeTool = new ExternalToolChoice(settings.ExternalTools.MergeTool.Trim(), settings.ExternalTools.MergePath.Trim(), settings.ExternalTools.MergeArguments.Trim());
            _repositorySettings = settings.Repositories ?? new Dictionary<string, Settings.RepositorySettings>();
        }
        finally
        {
            _suppressSave = false;
        }
    }

    private void NormalizeLoadedSections(Settings settings)
    {
        settings.Commit.GuideColumn = Settings.CommitSettings.NormalizeGuideColumn(settings.Commit.GuideColumn);

        var ui = settings.Ui;
        ui.Theme = NormalizeTheme(ui.Theme);
        ui.Accent = NormalizeAccent(ui.Accent);
        var uiFont = new FontSelection(
            ui.UiFontFamily.Trim(),
            ui.UiFontSize is >= 8 and <= 32 ? ui.UiFontSize : Settings.UiSettings.DefaultUiFontSize,
            FontSelection.ParseWeight(ui.UiFontWeight)).Normalize();
        ui.UiFontFamily = uiFont.Family;
        ui.UiFontSize = uiFont.Size;
        ui.UiFontWeight = uiFont.Weight.ToString();
        var diffFont = new FontSelection(
            DiffFontSettings.ReadFamily(ui.DiffFontFamily, Settings.UiSettings.DefaultDiffFontFamily),
            DiffFontSettings.ReadSize(ui.DiffFontSize, Settings.UiSettings.DefaultDiffFontSize),
            FontSelection.ParseWeight(ui.DiffFontWeight)).Normalize();
        ui.DiffFontFamily = diffFont.Family;
        ui.DiffFontSize = diffFont.Size;
        ui.DiffFontWeight = diffFont.Weight.ToString();
        ui.DiffViewMode = string.Equals(ui.DiffViewMode, nameof(DiffViewMode.SideBySide), StringComparison.OrdinalIgnoreCase)
            ? nameof(DiffViewMode.SideBySide)
            : nameof(DiffViewMode.Inline);
        ui.ImageDiffMode = NormalizeImageDiffMode(ui.ImageDiffMode);
        SyntaxPreferences.From(ui).WriteTo(ui);
        ui.BrowserTreeWidth = ui.BrowserTreeWidth is > 0 and < 100000 ? ui.BrowserTreeWidth : 0;
        ui.CommitWindowFilesWidth = ui.CommitWindowFilesWidth is > 0 and < 100000 ? ui.CommitWindowFilesWidth : 0;
        ui.CommitWindowHeaderHeight = ui.CommitWindowHeaderHeight is > 0 and < 100000 ? ui.CommitWindowHeaderHeight : 0;

        var layout = settings.Layout;
        layout.Mode = LayoutModeText.ToSetting(LayoutModeText.Parse(layout.Mode));
        layout.HistoryHeight = NormalizeLayoutSize(layout.HistoryHeight, LayoutLimits.HistoryMinHeight, Settings.LayoutSettings.DefaultHistoryHeight);
        layout.FilesWidth = NormalizeLayoutSize(layout.FilesWidth, LayoutLimits.FilesMinWidth, Settings.LayoutSettings.DefaultFilesWidth);
        layout.RightDetailsWidth = NormalizeLayoutSize(layout.RightDetailsWidth, LayoutLimits.RightDetailsMinWidth, Settings.LayoutSettings.DefaultRightDetailsWidth);
        layout.RightFilesHeight = NormalizeLayoutSize(layout.RightFilesHeight, LayoutLimits.RightFilesMinHeight, Settings.LayoutSettings.DefaultRightFilesHeight);
        layout.OffFilesWidth = NormalizeLayoutSize(layout.OffFilesWidth, LayoutLimits.FilesMinWidth, Settings.LayoutSettings.DefaultOffFilesWidth);
        layout.ChangesListWidth = NormalizeLayoutSize(layout.ChangesListWidth, LayoutLimits.ChangesListMinWidth, Settings.LayoutSettings.DefaultChangesListWidth);
        layout.CommitHeaderHeight = Math.Max(0, layout.CommitHeaderHeight);
        layout.HistoryColumns.Graph = NormalizeHistoryColumnWidth(layout.HistoryColumns.Graph, Settings.LayoutSettings.HistoryColumnSettings.DefaultGraph);
        layout.HistoryColumns.Author = NormalizeHistoryColumnWidth(layout.HistoryColumns.Author, Settings.LayoutSettings.HistoryColumnSettings.DefaultAuthor);
        layout.HistoryColumns.Date = NormalizeHistoryColumnWidth(layout.HistoryColumns.Date, Settings.LayoutSettings.HistoryColumnSettings.DefaultDate);
        layout.HistoryColumns.Commit = NormalizeHistoryColumnWidth(layout.HistoryColumns.Commit, Settings.LayoutSettings.HistoryColumnSettings.DefaultCommit);
    }

    private static double NormalizeLayoutSize(double value, double minimum, double fallback) =>
        value > 0 ? Math.Max(minimum, value) : fallback;

    private static double NormalizeHistoryColumnWidth(double value, double fallback) =>
        value > 40 ? value : fallback;

    private static string NormalizeImageDiffMode(string? mode) =>
        string.Equals(mode, nameof(ImageDiffMode.Swipe), StringComparison.OrdinalIgnoreCase) ? nameof(ImageDiffMode.Swipe)
        : string.Equals(mode, nameof(ImageDiffMode.OnionSkin), StringComparison.OrdinalIgnoreCase) ? nameof(ImageDiffMode.OnionSkin)
        : nameof(ImageDiffMode.TwoUp);

    public async Task InitializeAsync()
    {
        LoadPreferences();
        var settings = _loadedSettings!;
        _suppressSave = true;
        try
        {
            foreach (var path in settings.RecentRepositories)
            {
                if (RecentRepositories.Count == MaxRecentRepositories)
                {
                    break;
                }

                if (!string.IsNullOrWhiteSpace(path) && !RecentRepositories.Any(existing => PathText.Same(existing.Path, path)))
                {
                    RecentRepositories.Add(new RecentRepoItem(path, GetRecentName(path)));
                }
            }

            UpdateRecentState();

            foreach (var path in settings.OpenRepositories)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                // The next save writes only the tabs and the failed list, so this path leaves the settings.
                // A dead share can block the check for many seconds.
                if (!OpensWithoutTabs && await Task.Run(() => RestorePathRule.IsDeleted(path, ReadAttributes, OperatingSystem.IsWindows())))
                {
                    _fileLog?.Info("app", $"Did not restore a folder that no longer exists: {path}");
                    continue;
                }

                if (OpensWithoutTabs || await OpenTabInternalAsync(path, keepOrder: true) is null)
                {
                    AddFailedRepository(path);
                }
            }

            if (!string.IsNullOrWhiteSpace(settings.ActiveRepository))
            {
                ActiveTab = Tabs.FirstOrDefault(tab => PathText.Same(tab.RepoPath, settings.ActiveRepository))
                    ?? Tabs.FirstOrDefault();
            }
            else
            {
                ActiveTab = Tabs.FirstOrDefault();
            }

            if (!string.IsNullOrWhiteSpace(StartupFolder))
            {
                await OpenRepositoryAsync(StartupFolder);
            }
        }
        finally
        {
            _suppressSave = false;
            _isRestoringTabs = false;
            UpdateState();
            SaveSettings();
        }
    }

    /// <returns>The tab of the repository, or null when it cannot be opened.</returns>
    public async Task<RepoTabViewModel?> OpenRepositoryAsync(string path)
    {
        var tab = await OpenTabInternalAsync(path);
        if (tab is null)
        {
            return null;
        }

        RemoveFailedRepositoryPath(tab.RepoPath);
        KeepTabOpenedDuringRestore(tab);
        ActiveTab = tab;
        AddRecent(tab.RepoPath);
        UpdateState();
        SaveSettings();
        return tab;
    }

    private void KeepTabOpenedDuringRestore(RepoTabViewModel tab)
    {
        if (!_isRestoringTabs || _loadedSettings is not { } settings)
        {
            return;
        }

        settings.ActiveRepository = tab.RepoPath;
        if (!settings.OpenRepositories.Any(path => PathText.Same(path, tab.RepoPath)))
        {
            // A new list: InitializeAsync still walks the old one.
            settings.OpenRepositories = [.. settings.OpenRepositories, tab.RepoPath];
        }
    }

    public Task RetryFailedRepositoryAsync(FailedRepositoryItem item) => OpenRepositoryAsync(item.Path);

    public void RemoveFailedRepository(FailedRepositoryItem item)
    {
        if (!FailedRepositories.Remove(item))
        {
            return;
        }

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

        RemoveFailedRepositoryPath(tab.RepoPath);
        KeepTabOpenedDuringRestore(tab);
        ActiveTab = tab;
        UpdateState();
        SaveSettings();
    }

    /// <summary>What a switch to a branch of another worktree does instead of a checkout.</summary>
    public async Task OpenBranchWorktreeAsync(BranchWorktree worktree)
    {
        if (worktree.IsMissing)
        {
            StatusMessage = DisabledActionRules.CheckoutBlockedReason(isCurrentBranch: false, worktree)!;
            return;
        }

        await OpenWorktreeTabAsync(worktree.Path);
    }

    public void SetLayout(LayoutMode layout) => Layout = layout;

    public void SetSidebarMode(SidebarMode mode)
    {
        if (SidebarMode == mode)
        {
            return;
        }

        SidebarMode = mode;
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    public void SetTheme(string theme) => Theme = NormalizeTheme(theme);

    public SettingsPreviewSession<SettingsDialogResult> BeginSettingsPreview(
        string? repoPath,
        Action<SettingsDialogResult> applyToUi)
    {
        _closeQuestionTurnedOff = false;
        _closeTabQuestionTurnedOff = false;
        return new(
            CreateSettingsDialogResult(repoPath),
            result =>
            {
                ApplySettingsDialogResult(result, repoPath);
                applyToUi(result);
            },
            _saveGate,
            SaveSettings);
    }

    public SettingsDialogResult CreateSettingsDialogResult(string? repoPath)
    {
        var repository = GetRepositorySettings(repoPath);
        return new SettingsDialogResult(
            GitPath,
            EditorCommand,
            TerminalCommand,
            AutoFetchMinutes,
            Theme,
            Accent,
            UiFontSelection,
            Diff.Font,
            repository.DisplayName,
            repository.BaseBranch,
            PullBehaviorText.Parse(repository.PullBehavior),
            repository.IgnoreDirtySubmodules,
            WorktreePathTemplate,
            WorktreeActiveThresholdMinutes,
            WorktreeInitSubmodules,
            WorktreeOpenInVsCode)
        {
            ShowCommitGuide = ShowCommitGuide,
            CommitGuideColumn = CommitGuideColumn,
            DiffTool = DiffTool,
            MergeTool = MergeTool,
            BranchesAsTree = BranchesAsTree,
            FilesAsTree = FilesAsTree,
            HighlightRows = HighlightRows,
            Snapshots = Snapshots,
            ConfirmClose = ConfirmClose,
            ConfirmCloseTab = ConfirmCloseTab,
            Syntax = Syntax,
        };
    }

    public void ApplySettingsDialogResult(SettingsDialogResult result, string? repoPath)
    {
        var gitPath = result.GitPath?.Trim() ?? string.Empty;
        if (!string.Equals(GitPath, gitPath, StringComparison.Ordinal))
        {
            GitPath = gitPath;
            _gitRunner = null;
        }

        EditorCommand = string.IsNullOrWhiteSpace(result.EditorCommand) ? Settings.GeneralSettings.DefaultEditorCommand : result.EditorCommand.Trim();
        TerminalCommand = result.TerminalCommand?.Trim() ?? string.Empty;
        AutoFetchMinutes = Math.Clamp(result.AutoFetchMinutes, 0, 1440);
        Snapshots = result.Snapshots.Normalize();
        Theme = NormalizeTheme(result.Theme);
        Accent = NormalizeAccent(result.Accent);
        UiFontSelection = result.UiFont.Normalize();
        Diff.Font = result.DiffFont.Normalize();
        WorktreePathTemplate = string.IsNullOrWhiteSpace(result.WorktreePathTemplate)
            ? Settings.WorktreeSettings.DefaultPathTemplate
            : result.WorktreePathTemplate.Trim();
        WorktreeActiveThresholdMinutes = Math.Clamp(result.WorktreeActiveThresholdMinutes, 1, 1440);
        WorktreeInitSubmodules = result.WorktreeInitSubmodules;
        WorktreeOpenInVsCode = result.WorktreeOpenInVsCode;
        ShowCommitGuide = result.ShowCommitGuide;
        BranchesAsTree = result.BranchesAsTree;
        FilesAsTree = result.FilesAsTree;
        HighlightRows = result.HighlightRows;
        ConfirmClose = result.ConfirmClose && !_closeQuestionTurnedOff;
        ConfirmCloseTab = result.ConfirmCloseTab && !_closeTabQuestionTurnedOff;
        UseSyntax(result.Syntax);
        CommitGuideColumn = Settings.CommitSettings.NormalizeGuideColumn(result.CommitGuideColumn);
        DiffTool = result.DiffTool;
        MergeTool = result.MergeTool;
        if (!string.IsNullOrWhiteSpace(repoPath))
        {
            UpdateRepositorySettings(
                repoPath,
                result.RepositoryDisplayName?.Trim() ?? string.Empty,
                result.RepositoryBaseBranch?.Trim() ?? string.Empty,
                result.RepositoryPullBehavior,
                result.RepositoryIgnoreDirtySubmodules);
        }

        SaveSettings();
    }

    public Settings.RepositorySettings GetRepositorySettings(string? repoPath)
    {
        if (string.IsNullOrWhiteSpace(repoPath))
        {
            return new Settings.RepositorySettings();
        }

        var key = FindRepositorySettingsKey(GetRepositorySettingsKey(repoPath));
        return key is not null ? _repositorySettings[key] : new Settings.RepositorySettings();
    }

    public string GetRepositoryBaseBranch(string repoPath) =>
        GetRepositorySettings(repoPath).BaseBranch;

    public void SetRepositoryDisplayName(string repoPath, string? displayName)
    {
        var repository = GetOrCreateRepositorySettings(repoPath);
        repository.DisplayName = string.IsNullOrWhiteSpace(displayName) ? string.Empty : displayName.Trim();
        if (repository.IsEmpty)
        {
            var key = GetRepositorySettingsKey(repoPath);
            _repositorySettings.Remove(FindRepositorySettingsKey(key) ?? key);
        }

        ApplyRepositoryDisplayNames();
        SaveSettings();
    }

    public void ApplyRepositoryDisplayNames()
    {
        foreach (var tab in Tabs)
        {
            tab.SetDisplayName(GetRepositorySettings(tab.RepoPath).DisplayName);
        }

        for (var i = 0; i < RecentRepositories.Count; i++)
        {
            var item = RecentRepositories[i];
            var name = GetRecentName(item.Path);
            if (name != item.Name)
            {
                RecentRepositories[i] = item with { Name = name };
            }
        }
    }

    public void DismissRepositoryHealthSuggestion(string repoPath)
    {
        var repository = GetOrCreateRepositorySettings(repoPath);
        repository.HealthSuggestionDismissed = true;
        SaveSettings();
    }

    public void SaveRepositoryHistoryGraphWidth(string repoPath, double width)
    {
        var repository = GetOrCreateRepositorySettings(repoPath);
        repository.HistoryGraphWidth = Math.Max(60, width);
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    public void ClearRepositoryHistoryGraphWidth(string repoPath)
    {
        var key = FindRepositorySettingsKey(GetRepositorySettingsKey(repoPath));
        if (key is null || _repositorySettings[key].HistoryGraphWidth <= 0)
        {
            return;
        }

        _repositorySettings[key].HistoryGraphWidth = 0;
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    public void AllowGuardFingerprint(string repoPath, string fingerprint)
    {
        GetOrCreateRepositorySettings(repoPath).AllowGuardFingerprint(fingerprint);
        SaveSettings();
    }

    private Settings.RepositorySettings GetOrCreateRepositorySettings(string repoPath)
    {
        var repositoryKey = GetRepositorySettingsKey(repoPath);
        var key = FindRepositorySettingsKey(repositoryKey) ?? repositoryKey;
        if (!_repositorySettings.TryGetValue(key, out var repository))
        {
            repository = new Settings.RepositorySettings();
            _repositorySettings[key] = repository;
        }

        return repository;
    }

    // Main repositories and their worktrees share settings under the main folder path.
    private string GetRepositorySettingsKey(string repoPath)
    {
        var fullPath = TryGetFullPath(repoPath);
        var tab = Tabs.FirstOrDefault(tab => PathText.Same(tab.RepoPath, fullPath));
        return tab is not null ? GetRepositorySettingsKey(tab.Session) : fullPath;
    }

    private static string GetRepositorySettingsKey(RepoSession session)
    {
        var commonDir = TryGetFullPath(session.CommonDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(
                Path.GetFileName(commonDir),
                ".git",
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            return Path.GetDirectoryName(commonDir) ?? commonDir;
        }

        return TryGetFullPath(session.RepoPath);
    }

    private string? FindRepositorySettingsKey(string key) =>
        _repositorySettings.Keys.FirstOrDefault(existing => PathText.Same(existing, key));

    private void UpdateRepositorySettings(
        string repoPath,
        string displayName,
        string baseBranch,
        PullBehavior pullBehavior,
        bool ignoreDirtySubmodules)
    {
        var isDefault = displayName.Length == 0
            && baseBranch.Length == 0
            && pullBehavior == PullBehavior.Default
            && !ignoreDirtySubmodules;
        var existingKey = FindRepositorySettingsKey(GetRepositorySettingsKey(repoPath));
        if (existingKey is null && isDefault)
        {
            return;
        }

        var repository = GetOrCreateRepositorySettings(repoPath);
        repository.DisplayName = displayName;
        repository.BaseBranch = baseBranch;
        repository.PullBehavior = PullBehaviorText.ToSetting(pullBehavior);
        repository.IgnoreDirtySubmodules = ignoreDirtySubmodules;
        if (repository.IsEmpty)
        {
            _repositorySettings.Remove(existingKey ?? GetRepositorySettingsKey(repoPath));
        }
    }

    public void PersistPreferences() => SaveSettings();

    internal void TurnOffCloseQuestion()
    {
        _closeQuestionTurnedOff = true;
        ConfirmClose = false;
        SaveSettings();
    }

    internal void TurnOffCloseTabQuestion()
    {
        _closeTabQuestionTurnedOff = true;
        ConfirmCloseTab = false;
        SaveSettings();
    }

    public void SetStartupGitPath(string gitPath)
    {
        GitPath = gitPath.Trim();
        _gitRunner = null;
        if (_loadedSettings is not { } settings)
        {
            return;
        }

        settings.General ??= new();
        settings.General.GitPath = GitPath;
        if (_settingsStore.IsReadOnly)
        {
            return;
        }

        try
        {
            _settingsStore.Save(settings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            StatusMessage = UiErrors.Failed(_fileLog, "Could not save the settings. Check that the settings folder is writable.", exception);
        }
    }

    public void UpdateHistoryColumnWidths(HistoryColumnWidths widths)
    {
        HistoryAuthorColumnWidth = Math.Max(40, widths.AuthorWidth);
        HistoryDateColumnWidth = Math.Max(40, widths.DateWidth);
        HistoryCommitColumnWidth = Math.Max(40, widths.CommitWidth);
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
        SidebarWidth = Math.Max(LayoutLimits.SidebarMinWidth, sidebarWidth);
        HistoryHeight = Math.Max(LayoutLimits.HistoryMinHeight, historyHeight);
        FilesWidth = Math.Max(LayoutLimits.FilesMinWidth, filesWidth);
        RightDetailsWidth = Math.Max(LayoutLimits.RightDetailsMinWidth, rightDetailsWidth);
        RightFilesHeight = Math.Max(LayoutLimits.RightFilesMinHeight, rightFilesHeight);
        OffFilesWidth = Math.Max(LayoutLimits.FilesMinWidth, offFilesWidth);
        ChangesListWidth = Math.Max(LayoutLimits.ChangesListMinWidth, changesListWidth);
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    public void SaveCommitHeaderHeight(double height)
    {
        CommitHeaderHeight = height;
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    public void SaveWindowPlacement(int? x, int? y, double width, double height, bool maximized)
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

    public void SaveBrowserWindow(BrowserWindowState state)
    {
        BrowserWindow = state;
        BrowserTreeWidth = state.TreeWidth;
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    public void SaveCommitWindow(CommitWindowState state)
    {
        CommitWindow = state;
        SettingsModel.Ui.CommitWindowFilesWidth = state.FilesWidth;
        SettingsModel.Ui.CommitWindowHeaderHeight = state.HeaderHeight;
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    public Settings.WindowSettings? DialogSize(string kind) =>
        _loadedSettings?.DialogWindows.GetValueOrDefault(kind);

    public void SaveDialogSize(string kind, double width, double height, bool maximized)
    {
        if (_loadedSettings is not { } settings)
        {
            return;
        }

        var window = settings.DialogWindows.GetValueOrDefault(kind) ?? new();
        window.Width = width;
        window.Height = height;
        window.Maximized = maximized;
        settings.DialogWindows[kind] = window;
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    public void SaveBrowserHistoryFirstParent(bool value) => BrowserHistoryFirstParent = value;

    private bool BrowserHistoryFirstParent
    {
        get => SettingsModel.Ui.BrowserHistoryFirstParent;
        set
        {
            var ui = SettingsModel.Ui;
            if (SetProperty(ui.BrowserHistoryFirstParent, value, ui, static (settings, firstParent) => settings.BrowserHistoryFirstParent = firstParent)
                && !_suppressSave)
            {
                SaveSettings();
            }
        }
    }

    private double BrowserTreeWidth
    {
        get => SettingsModel.Ui.BrowserTreeWidth;
        set
        {
            var ui = SettingsModel.Ui;
            SetProperty(ui.BrowserTreeWidth, value, ui, static (settings, width) => settings.BrowserTreeWidth = width);
        }
    }

    /// <summary>
    /// Call it right before a dialog of a tab opens. The reads before it can take long, and the user can close the tab
    /// or go to another one. Then the command ends with no dialog.
    /// </summary>
    public void BeginDialog(RepoTabViewModel tab)
    {
        if (!ReferenceEquals(ActiveTab, tab))
        {
            throw new OperationCanceledException("The tab of the dialog is not active any more.");
        }

        tab.DialogCommands.DialogOpens();
    }

    public void MoveTab(RepoTabViewModel tab, int newIndex)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        newIndex = Math.Clamp(newIndex, 0, Tabs.Count - 1);
        if (newIndex == index)
        {
            return;
        }

        if (ReferenceEquals(tab, ActiveTab))
        {
            // A ListBox clears the selection when the selected item itself moves, so its neighbors move instead.
            for (; index < newIndex; index++)
            {
                Tabs.Move(index + 1, index);
            }

            for (; index > newIndex; index--)
            {
                Tabs.Move(index - 1, index);
            }
        }
        else
        {
            Tabs.Move(index, newIndex);
        }

        SaveSettings();
    }

    public void CloseTab(RepoTabViewModel tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        var wasActive = ReferenceEquals(ActiveTab, tab);
        tab.Drafts.Flush();
        tab.Progress.Cancel();
        Tabs.RemoveAt(index);
        tab.Dispose();
        // The tabs of its worktrees share the index.
        if (!Tabs.Any(other => PathText.Same(other.Session.CommonDir, tab.Session.CommonDir)))
        {
            _pathIndexCoordinator.Release(tab.Session.CommonDir);
        }

        if (wasActive)
        {
            ActiveTab = index > 0 ? Tabs[index - 1] : Tabs.FirstOrDefault();
        }

        _transientStatuses.Remove(tab);
        _keptStatusMessages.Remove(tab);
        // Worktrees and submodules open from their repository and do not belong to the list.
        if (PathText.Same(tab.Session.CommonDir, Path.Combine(tab.RepoPath, ".git")))
        {
            AddRecent(tab.RepoPath);
        }

        UpdateState();
        SaveSettings();
    }

    public void CloseTabsForPath(string path)
    {
        foreach (var tab in TabsForPath(path))
        {
            CloseTab(tab);
        }
    }

    public bool HasRunningOperationForPath(string path) =>
        TabsForPath(path).Any(tab => tab.IsBusy);

    private List<RepoTabViewModel> TabsForPath(string path)
    {
        var root = TryGetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootWithSeparator = root + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return Tabs.Where(tab =>
        {
            var candidate = TryGetFullPath(tab.RepoPath);
            return string.Equals(candidate, root, comparison)
                || candidate.StartsWith(rootWithSeparator, comparison);
        }).ToList();
    }

    public string? GetCommitDraft(RepoTabViewModel tab) => GetDraft(tab, repository => repository.CommitDrafts);

    private T? GetDraft<T>(RepoTabViewModel tab, Func<Settings.RepositorySettings, Dictionary<string, T>?> select)
        where T : class
    {
        var key = FindRepositorySettingsKey(GetRepositorySettingsKey(tab.Session));
        var drafts = key is null ? null : select(_repositorySettings[key]);
        var draftKey = drafts?.Keys.FirstOrDefault(existing => PathText.Same(existing, tab.RepoPath));
        return draftKey is null ? null : drafts![draftKey];
    }

    private void StoreDraft<T>(RepoTabViewModel tab, T? draft, Func<Settings.RepositorySettings, Dictionary<string, T>> select)
        where T : class
    {
        var repositoryKey = GetRepositorySettingsKey(tab.Session);
        var existingKey = FindRepositorySettingsKey(repositoryKey);
        var draftKey = TryGetFullPath(tab.RepoPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (draft is null)
        {
            if (existingKey is null)
            {
                return;
            }

            var repository = _repositorySettings[existingKey];
            var drafts = select(repository);
            var stored = drafts.Keys.FirstOrDefault(existing => PathText.Same(existing, draftKey));
            if (stored is null)
            {
                return;
            }

            drafts.Remove(stored);
            if (repository.IsEmpty)
            {
                _repositorySettings.Remove(existingKey);
            }

            return;
        }

        var key = existingKey ?? repositoryKey;
        if (!_repositorySettings.TryGetValue(key, out var target))
        {
            target = new Settings.RepositorySettings();
            _repositorySettings[key] = target;
        }

        var values = select(target);
        var existingDraft = values.Keys.FirstOrDefault(existing => PathText.Same(existing, draftKey));
        values[existingDraft ?? draftKey] = draft;
    }

    // No save here: the next SaveSettings call writes the folder state.
    private void StoreSidebarFolders(RepoTabViewModel tab, Settings.SidebarFolderSettings folders)
    {
        var repositoryKey = GetRepositorySettingsKey(tab.Session);
        var existingKey = FindRepositorySettingsKey(repositoryKey);
        if (existingKey is null && folders.IsEmpty)
        {
            return;
        }

        var repository = GetOrCreateRepositorySettings(repositoryKey);
        // Copy only the lists, so unknown keys of the stored object stay.
        repository.SidebarFolders.Expanded = [.. folders.Expanded];
        repository.SidebarFolders.Collapsed = [.. folders.Collapsed];
        if (repository.IsEmpty)
        {
            _repositorySettings.Remove(existingKey ?? repositoryKey);
        }
    }

    /// <summary>Keeps a message of a tab that is not active until the user opens it. The status bar belongs to the active tab.</summary>
    internal void KeepStatusMessage(RepoTabViewModel tab, string text)
    {
        if (Tabs.Contains(tab))
        {
            _keptStatusMessages[tab] = text;
        }
    }

    /// <summary>Shows a result of a tab. It shows nothing when the user left the tab.</summary>
    internal void ShowTabStatus(RepoTabViewModel tab, string text)
    {
        if (ReferenceEquals(ActiveTab, tab))
        {
            StatusMessage = text;
        }
    }

    partial void OnActiveTabChanging(RepoTabViewModel? oldValue, RepoTabViewModel? newValue)
    {
        oldValue?.ClearWorkingDiffSelection();
        // Remove the loading text of the tab that is left. It runs before OnActiveTabChanged, so a kept
        // refresh error of the new tab can still replace the restored result.
        if (oldValue is not null && _transientStatuses.TryGetValue(oldValue, out var transientStatus))
        {
            StatusMessage = transientStatus.Apply(StatusMessage, null);
        }

        // A message is about the tab that is left. A read-only settings warning and the close state are not.
        if (oldValue is not null && !_settingsStore.IsReadOnly && StatusMessage != ProgressStopText.WaitingForClose)
        {
            StatusMessage = DefaultStatusMessage;
        }
    }

    partial void OnActiveTabChanged(RepoTabViewModel? value)
    {
        if (_activeProgressTab is not null)
        {
            _activeProgressTab.Progress.PropertyChanged -= OnActiveProgressChanged;
            _activeProgressTab.PropertyChanged -= OnActiveTabPropertyChanged;
        }

        _activeProgressTab = value;
        if (_activeProgressTab is not null)
        {
            _activeProgressTab.Progress.PropertyChanged += OnActiveProgressChanged;
            _activeProgressTab.PropertyChanged += OnActiveTabPropertyChanged;
            if (_activeProgressTab.TakeRefreshError() is { } refreshError)
            {
                StatusMessage = refreshError;
            }

            if (_keptStatusMessages.Remove(_activeProgressTab, out var keptStatus))
            {
                StatusMessage = keptStatus;
            }
        }

        OnPropertyChanged(nameof(CanRunCommands));
        OnPropertyChanged(nameof(CanRebaseInteractively));
        OnPropertyChanged(nameof(CanStageAll));
        OnPropertyChanged(nameof(CanDiscard));
        OnPropertyChanged(nameof(DiscardToolTip));
        OnPropertyChanged(nameof(IsProgressVisible));
        OnPropertyChanged(nameof(HasChangesBadge));
        OnPropertyChanged(nameof(HasAheadBadge));
        OnPropertyChanged(nameof(HasBehindBadge));
        OnPropertyChanged(nameof(IsChangesOverlayVisible));
        OnPropertyChanged(nameof(IsBlameOverlayVisible));
        OnPropertyChanged(nameof(IsFileHistoryOverlayVisible));
        NotifyCoveredDiffs();
        HasActiveTab = value is not null;
        IsEmpty = Tabs.Count == 0;
        UpdateRefreshModes();
        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    private void NotifyCoveredDiffs()
    {
        OnPropertyChanged(nameof(IsHistoryDiffCovered));
        OnPropertyChanged(nameof(IsChangesDiffCovered));
    }

    private void OnDiffPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DiffDisplayViewModel.IgnoreLineEndingChanges):
            case nameof(DiffDisplayViewModel.IgnoreWhitespaceChanges):
                foreach (var tab in Tabs)
                {
                    tab.DiffWhitespace = Diff.Whitespace;
                }

                break;
            case nameof(DiffDisplayViewModel.Mode):
            case nameof(DiffDisplayViewModel.CompactLineHeight):
            case nameof(DiffDisplayViewModel.ImageMode):
                break;
            default:
                return;
        }

        if (!_suppressSave)
        {
            SaveSettings();
        }
    }

    private void OnActiveProgressChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TabProgress.IsVisible))
        {
            OnPropertyChanged(nameof(CanRunCommands));
            OnPropertyChanged(nameof(CanRebaseInteractively));
            OnPropertyChanged(nameof(CanStageAll));
            OnPropertyChanged(nameof(CanDiscard));
            OnPropertyChanged(nameof(IsProgressVisible));
        }
    }

    private void OnActiveTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RepoTabViewModel.HasNoCommits)
            or nameof(RepoTabViewModel.SelectedChange)
            or nameof(RepoTabViewModel.IsChangesView))
        {
            OnPropertyChanged(nameof(CanDiscard));
            OnPropertyChanged(nameof(DiscardToolTip));
        }

        if (e.PropertyName == nameof(RepoTabViewModel.HasOperationBanner))
        {
            OnPropertyChanged(nameof(CanRebaseInteractively));
        }

        if (e.PropertyName == nameof(RepoTabViewModel.HasUnstagedChanges))
        {
            OnPropertyChanged(nameof(CanStageAll));
        }
        else if (e.PropertyName == nameof(RepoTabViewModel.IsChangesView))
        {
            OnPropertyChanged(nameof(IsChangesOverlayVisible));
            NotifyCoveredDiffs();
        }
        else if (e.PropertyName == nameof(RepoTabViewModel.IsFileHistoryView))
        {
            OnPropertyChanged(nameof(IsFileHistoryOverlayVisible));
            NotifyCoveredDiffs();
        }
        else if (e.PropertyName == nameof(RepoTabViewModel.IsBlameView))
        {
            OnPropertyChanged(nameof(IsBlameOverlayVisible));
            NotifyCoveredDiffs();
        }
        else if (e.PropertyName == nameof(RepoTabViewModel.HasChanges))
        {
            OnPropertyChanged(nameof(HasChangesBadge));
            OnPropertyChanged(nameof(CanDiscard));
            OnPropertyChanged(nameof(DiscardToolTip));
        }
        else if (e.PropertyName == nameof(RepoTabViewModel.HasAhead))
        {
            OnPropertyChanged(nameof(HasAheadBadge));
        }
        else if (e.PropertyName == nameof(RepoTabViewModel.HasBehind))
        {
            OnPropertyChanged(nameof(HasBehindBadge));
        }
    }

    private async Task<RepoTabViewModel?> OpenTabInternalAsync(string path, bool keepOrder = false)
    {
        var fullPath = TryGetFullPath(path);
        try
        {
            var existing = Tabs.FirstOrDefault(tab => PathText.Same(tab.RepoPath, fullPath));
            if (existing is not null)
            {
                return existing;
            }

            var runner = await GetRunnerAsync();
            var tabFolder = Path.GetFileName(fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var tabRunner = _fileLog is null
                ? runner
                : new GitRunner(runner.ExecutablePath, new TabCommandLog(_fileLog, string.IsNullOrEmpty(tabFolder) ? fullPath : tabFolder), _askPass, runner.Version);
            // OpenAsync looks for the folder before its first await, and a dead share blocks there.
            var session = await Task.Run(() => RepoSession.OpenAsync(tabRunner, fullPath, mutatingGateFactory: GetOrCreateMutatingGate));
            var openTab = Tabs.FirstOrDefault(tab => PathText.Same(tab.RepoPath, session.RepoPath));
            if (openTab is not null)
            {
                return openTab;
            }

            var repository = GetRepositorySettings(GetRepositorySettingsKey(session));
            var graphWidth = repository.HistoryGraphWidth > 0
                ? Math.Max(60, repository.HistoryGraphWidth)
                : HistoryGraphColumnWidth;
            var tab = new RepoTabViewModel(session, _platformShell, _ui, _fileLog, _cacheDirectory, _pathIndexCoordinator, _autoFetchCoordinator, _worktreeStatusSlots, _syntax)
            {
                SubjectLimit = CommitGuideColumn,
                BaseBranch = repository.BaseBranch,
                IgnoreDirtySubmodules = repository.IgnoreDirtySubmodules,
                HasCustomGraphWidth = repository.HistoryGraphWidth > 0,
                BranchesAsTree = BranchesAsTree,
                FilesAsTree = FilesAsTree,
                DiffWhitespace = Diff.Whitespace,
                SidebarFolders = new() { Expanded = [.. repository.SidebarFolders.Expanded], Collapsed = [.. repository.SidebarFolders.Collapsed] },
            };
            tab.Health.HealthSuggestionDismissed = repository.HealthSuggestionDismissed;
            tab.WorktreeList.WorktreeActiveThresholdMinutes = WorktreeActiveThresholdMinutes;
            tab.CommitSucceeded += message =>
            {
                GetOrCreateRepositorySettings(GetRepositorySettingsKey(session)).RememberCommitMessage(message);
                SaveSettings();
            };
            tab.Drafts.CommitDraftChanged += text =>
            {
                StoreDraft(tab, text, repository => repository.CommitDrafts ??= new());
                SaveSettings();
            };
            tab.Drafts.AmendDraftChanged += draft =>
            {
                StoreDraft(tab, draft, repository => repository.AmendDrafts ??= new());
                SaveSettings();
            };
            tab.Drafts.AmendDraftDropped += text =>
                GetOrCreateRepositorySettings(GetRepositorySettingsKey(session)).RememberCommitMessage(text);
            tab.SidebarFoldersChanged += folders => StoreSidebarFolders(tab, folders);
            tab.SetRefreshMode(RefreshModeOf(tab));
            tab.SetDisplayName(repository.DisplayName);
            tab.Drafts.CommitDraft = GetCommitDraft(tab);
            tab.Drafts.AmendDraft = GetDraft(tab, repository => repository.AmendDrafts);
            if (string.IsNullOrEmpty(tab.CommitMessage) && tab.Drafts.CommitDraft is { } draft)
            {
                tab.CommitMessage = draft;
            }

            tab.SetAutoFetchMinutes(AutoFetchMinutes);
            tab.Snapshots.Use(Snapshots);
            var transientStatus = new TransientStatus();
            _transientStatuses[tab] = transientStatus;
            tab.SearchStatusChanged += text =>
            {
                if (ReferenceEquals(ActiveTab, tab))
                {
                    StatusMessage = transientStatus.Apply(StatusMessage, text);
                }
            };
            tab.RefreshFailed += text =>
            {
                if (ReferenceEquals(ActiveTab, tab))
                {
                    StatusMessage = text;
                }
                else
                {
                    tab.KeepRefreshError(text);
                }
            };
            tab.HistoryColumns.GraphWidth = graphWidth;
            tab.HistoryColumns.AuthorWidth = HistoryAuthorColumnWidth;
            tab.HistoryColumns.DateWidth = HistoryDateColumnWidth;
            tab.HistoryColumns.CommitWidth = HistoryCommitColumnWidth;
            var insertIndex = Tabs.Count;
            for (var i = 0; !keepOrder && i < Tabs.Count; i++)
            {
                if (PathText.Same(Tabs[i].Session.CommonDir, session.CommonDir))
                {
                    insertIndex = i + 1;
                }
            }

            Tabs.Insert(Math.Min(insertIndex, Tabs.Count), tab);
            var history = tab.LoadHistoryAsync();
            var info = RefreshTabInfoSafeAsync(tab);
            tab.FirstLoad = Task.WhenAll(history, info);
            _ui.Observe(history, "Load history");
            _ui.Observe(info, "Refresh tab info");
            if (!_settingsStore.IsReadOnly)
            {
                StatusMessage = DefaultStatusMessage;
            }
            return tab;
        }
        catch (GitException exception)
        {
            var error = string.Join(' ', exception.StandardError.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (error.Length == 0)
            {
                error = exception.Message;
            }

            var safeDirectoryPath = error.Contains("dubious ownership", StringComparison.OrdinalIgnoreCase)
                ? GetErrorRepositoryPath(error, fullPath)
                : null;
            StatusMessage = safeDirectoryPath is null
                ? $"Cannot open repository: {error}"
                : $"Run: git config --global --add safe.directory \"{safeDirectoryPath}\". {error}";
            return null;
        }
        catch (GitNotFoundException exception)
        {
            StatusMessage = exception.Message;
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or DirectoryNotFoundException or System.ComponentModel.Win32Exception)
        {
            StatusMessage = UiErrors.Failed(_fileLog, "Could not open the repository. Check that the folder exists and that you can read it.", exception);
            return null;
        }
    }

    private static string GetErrorRepositoryPath(string error, string fallbackPath)
    {
        // Git reports the repository root here, which can differ from an opened subfolder.
        const string marker = "in repository at '";
        var start = error.IndexOf(marker, StringComparison.Ordinal);
        if (start >= 0)
        {
            start += marker.Length;
            var end = error.IndexOf('\'', start);
            if (end > start)
            {
                return error[start..end];
            }
        }

        return fallbackPath;
    }

    private void WarnSyntax(string message) => _fileLog?.Warn("syntax", message);

    internal GitLocator CreateGitLocator() => new(warn: message => _fileLog?.Warn("app", message));

    private async Task<GitRunner> GetRunnerAsync()
    {
        if (_gitRunner is not null)
        {
            return _gitRunner;
        }

        var location = await CreateGitLocator().LocateAsync(string.IsNullOrWhiteSpace(GitPath) ? null : GitPath);
        _gitRunner = new GitRunner(location.ExecutablePath, _fileLog, _askPass,
            GitVersion.TryParse(location.Version, out var version) ? version : null);
        return _gitRunner;
    }

    private async Task RefreshTabInfoSafeAsync(RepoTabViewModel tab)
    {
        try
        {
            await tab.RefreshInfoAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            _fileLog?.Error("app", $"Refresh tab info: {exception}");
        }
    }

    private SemaphoreSlim GetOrCreateMutatingGate(string commonDir)
    {
        var key = Path.GetFullPath(commonDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!_mutatingGates.TryGetValue(key, out var gate))
        {
            gate = new SemaphoreSlim(1, 1);
            _mutatingGates[key] = gate;
        }

        return gate;
    }

    public Task<string?> CreateBranchAsync(
        RepoTabViewModel tab,
        string branchName,
        bool checkout,
        string? startPoint,
        CancellationToken cancellationToken = default) =>
        tab.ExecuteAndRefreshAsync(async token =>
        {
            var operations = new BranchOps(tab.Session.Runner);
            if (checkout)
            {
                await operations.CreateAndCheckoutAsync(tab.RepoPath, branchName, startPoint, token);
            }
            else
            {
                await operations.CreateAsync(tab.RepoPath, branchName, startPoint, token);
            }

            StatusMessage = DefaultStatusMessage;
        }, cancellationToken);

    public Task<string?> CheckoutBranchAsync(
        RepoTabViewModel tab,
        string branchName,
        CancellationToken cancellationToken = default) =>
        tab.ExecuteAndRefreshAsync(async token =>
        {
            await new BranchOps(tab.Session.Runner).CheckoutAsync(tab.RepoPath, branchName, token);
            StatusMessage = DefaultStatusMessage;
        }, cancellationToken);

    public void RemoveRecentRepository(string path)
    {
        var existing = RecentRepositories.FirstOrDefault(item => PathText.Same(item.Path, path));
        if (existing is null)
        {
            return;
        }

        RecentRepositories.Remove(existing);
        UpdateRecentState();
        SaveSettings();
    }

    internal IReadOnlyList<RecentRepositoryRow> GetRecentRepositoryRows() =>
        RecentRepositories
            .Select(item => new RecentRepositoryRow(item.Path, item.Name, Tabs.Any(tab => PathText.Same(tab.RepoPath, item.Path))))
            .ToList();

    // A dead share can block the check for many seconds.
    internal Task<bool> IsDeletedFolderAsync(string path) =>
        Tabs.Any(tab => PathText.Same(tab.RepoPath, path))
            ? Task.FromResult(false)
            : Task.Run(() => RestorePathRule.IsDeleted(path, ReadAttributes, OperatingSystem.IsWindows()));

    private void AddRecent(string path)
    {
        var existing = RecentRepositories.FirstOrDefault(item => PathText.Same(item.Path, path));
        if (existing is not null)
        {
            RecentRepositories.Remove(existing);
        }

        RecentRepositories.Insert(0, new RecentRepoItem(path, GetRecentName(path)));
        while (RecentRepositories.Count > MaxRecentRepositories)
        {
            RecentRepositories.RemoveAt(RecentRepositories.Count - 1);
        }

        UpdateRecentState();
    }

    private string GetRecentName(string path)
    {
        // Not GetRepositorySettings: an open worktree would get the name of its main repository, and two rows would look the same.
        var key = FindRepositorySettingsKey(TryGetFullPath(path));
        var name = key is null ? null : _repositorySettings[key].DisplayName?.Trim();
        return string.IsNullOrEmpty(name) ? GetFolderName(path) : name;
    }

    private static string GetFolderName(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? path : name;
    }

    private void AddFailedRepository(string path)
    {
        var fullPath = TryGetFullPath(path);
        if (FailedRepositories.Any(item => PathText.Same(item.Path, fullPath)))
        {
            return;
        }

        FailedRepositories.Add(new FailedRepositoryItem(fullPath, OpensWithoutTabs));
    }

    private void RemoveFailedRepositoryPath(string path)
    {
        for (var i = FailedRepositories.Count - 1; i >= 0; i--)
        {
            if (PathText.Same(FailedRepositories[i].Path, path))
            {
                FailedRepositories.RemoveAt(i);
            }
        }
    }

    private void UpdateState()
    {
        HasActiveTab = ActiveTab is not null;
        IsEmpty = Tabs.Count == 0;
        HasFailedRepositories = FailedRepositories.Count > 0;
        UpdateRecentState();
    }

    private void UpdateRecentState()
    {
        HasRecent = RecentRepositories.Count > 0;
        HasNoRecent = !HasRecent;
    }

    private void SaveSettings()
    {
        if (_settingsStore.IsReadOnly || _saveGate.TrySkip())
        {
            return;
        }

        try
        {
            var settings = _loadedSettings ??= new Settings();
            // While the tabs of the last session still open, a save must not replace the full list with a partial one.
            if (!_isRestoringTabs)
            {
                var openRepositories = Tabs.Select(tab => tab.RepoPath).ToList();
                foreach (var failed in FailedRepositories)
                {
                    if (!openRepositories.Any(existing => PathText.Same(existing, failed.Path)))
                    {
                        openRepositories.Add(failed.Path);
                    }
                }

                settings.OpenRepositories = openRepositories;
                // A start without tabs opens nothing. The last active repository is then in the failed list.
                settings.ActiveRepository = ActiveTab?.RepoPath
                    ?? FailedRepositories.FirstOrDefault(failed => settings.ActiveRepository is { } last && PathText.Same(failed.Path, last))?.Path;
            }

            settings.RecentRepositories = RecentRepositories.Select(item => item.Path).ToList();
            settings.General ??= new();
            settings.General.GitPath = GitPath;
            settings.General.EditorCommand = EditorCommand;
            settings.General.TerminalCommand = TerminalCommand;
            settings.General.AutoFetchMinutes = AutoFetchMinutes;
            Snapshots.WriteTo(settings.Snapshots ??= new());
            settings.General.ConfirmClose = ConfirmClose;
            settings.General.ConfirmCloseTab = ConfirmCloseTab;
            settings.Window ??= new();
            settings.Window.X = WindowX;
            settings.Window.Y = WindowY;
            settings.Window.Width = WindowWidth;
            settings.Window.Height = WindowHeight;
            settings.Window.Maximized = WindowMaximized;
            settings.BrowserWindow ??= new();
            settings.BrowserWindow.X = BrowserWindow.X;
            settings.BrowserWindow.Y = BrowserWindow.Y;
            settings.BrowserWindow.Width = BrowserWindow.Width;
            settings.BrowserWindow.Height = BrowserWindow.Height;
            settings.BrowserWindow.Maximized = BrowserWindow.Maximized;
            settings.CommitWindow ??= new();
            settings.CommitWindow.X = CommitWindow.X;
            settings.CommitWindow.Y = CommitWindow.Y;
            settings.CommitWindow.Width = CommitWindow.Width;
            settings.CommitWindow.Height = CommitWindow.Height;
            settings.CommitWindow.Maximized = CommitWindow.Maximized;
            settings.Sidebar ??= new();
            settings.Sidebar.Mode = SidebarModeText.ToSetting(SidebarMode);
            settings.Sidebar.Width = SidebarWidth;
            settings.Sidebar.ScrollOffset = SidebarScrollOffset;
            settings.Sidebar.Sections ??= new();
            settings.Sidebar.Sections.WorkingCopy = SidebarWorkingCopyExpanded;
            settings.Sidebar.Sections.Branches = SidebarBranchesExpanded;
            settings.Sidebar.Sections.Worktrees = SidebarWorktreesExpanded;
            settings.Sidebar.Sections.Remotes = SidebarRemotesExpanded;
            settings.Sidebar.Sections.Tags = SidebarTagsExpanded;
            settings.Sidebar.Sections.Stash = SidebarStashExpanded;
            settings.Sidebar.Sections.Submodules = SidebarSubmodulesExpanded;
            settings.Worktree ??= new();
            settings.Worktree.ActiveThresholdMinutes = WorktreeActiveThresholdMinutes;
            settings.Worktree.PathTemplate = WorktreePathTemplate;
            settings.Worktree.InitSubmodules = WorktreeInitSubmodules;
            settings.Worktree.OpenInVsCode = WorktreeOpenInVsCode;
            settings.ExternalTools ??= new();
            settings.ExternalTools.DiffTool = DiffTool.ToolId;
            settings.ExternalTools.DiffPath = DiffTool.Path;
            settings.ExternalTools.DiffArguments = DiffTool.Arguments;
            settings.ExternalTools.MergeTool = MergeTool.ToolId;
            settings.ExternalTools.MergePath = MergeTool.Path;
            settings.ExternalTools.MergeArguments = MergeTool.Arguments;
            settings.Repositories = _repositorySettings;
            _settingsStore.Save(settings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            StatusMessage = UiErrors.Failed(_fileLog, "Could not save the settings. Check that the settings folder is writable.", exception);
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
        _ => Settings.UiSettings.DefaultTheme,
    };

    private string NormalizeAccent(string? accent)
    {
        var value = accent?.Trim() ?? string.Empty;
        if (value.Length == 0 || string.Equals(value, "System", StringComparison.OrdinalIgnoreCase))
        {
            return Settings.UiSettings.DefaultAccent;
        }

        return _toHexColor(value) ?? Settings.UiSettings.DefaultAccent;
    }

}
