using System.Text.Json;
using System.Text.Json.Serialization;

namespace Woodpile.Platform.Storage;

public sealed class Settings
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public List<string> OpenRepositories { get; set; } = [];

    public string? ActiveRepository { get; set; }

    public List<string> RecentRepositories { get; set; } = [];

    public GeneralSettings General { get; set; } = new();

    public WindowSettings Window { get; set; } = new();

    public WindowSettings BrowserWindow { get; set; } = new();

    public WindowSettings CommitWindow { get; set; } = new();

    // The size of each window of one kind. The keys are class names of the dialogs.
    public Dictionary<string, WindowSettings> DialogWindows { get; set; } = new();

    public LayoutSettings Layout { get; set; } = new();

    public SidebarSettings Sidebar { get; set; } = new();

    public UiSettings Ui { get; set; } = new();

    public FetchSettings Fetch { get; set; } = new();

    public PullSettings Pull { get; set; } = new();

    public PushSettings Push { get; set; } = new();

    public CommitSettings Commit { get; set; } = new();

    public WorktreeSettings Worktree { get; set; } = new();

    public SnapshotSettings Snapshots { get; set; } = new();

    public ExternalToolSettings ExternalTools { get; set; } = new();

    public Dictionary<string, RepositorySettings> Repositories { get; set; } = new();

    public sealed class GeneralSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public string GitPath { get; set; } = string.Empty;

        public const string DefaultEditorCommand = "code";

        public string EditorCommand { get; set; } = DefaultEditorCommand;

        public string TerminalCommand { get; set; } = string.Empty;

        public const int DefaultAutoFetchMinutes = 10;

        public int AutoFetchMinutes { get; set; } = DefaultAutoFetchMinutes;

        public const bool DefaultConfirmClose = true;

        public bool ConfirmClose { get; set; } = DefaultConfirmClose;

        public const bool DefaultConfirmCloseTab = true;

        public bool ConfirmCloseTab { get; set; } = DefaultConfirmCloseTab;
    }

    public sealed class RepositorySettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public string BaseBranch { get; set; } = string.Empty;

        public string DisplayName { get; set; } = string.Empty;

        public const string DefaultPullBehavior = "ff-only";

        public string PullBehavior { get; set; } = DefaultPullBehavior;

        public bool IgnoreDirtySubmodules { get; set; }

        public bool HealthSuggestionDismissed { get; set; }

        public double HistoryGraphWidth { get; set; }

        public List<string> RecentCommitMessages { get; set; } = [];

        public const int MaxAllowedGuardFingerprints = 500;

        // Hashes of the items that the check before a commit does not show again.
        public List<string> AllowedGuardFingerprints { get; set; } = [];

        public Dictionary<string, string> CommitDrafts { get; set; } = new();

        public Dictionary<string, AmendDraftSettings> AmendDrafts { get; set; } = new();

        public SidebarFolderSettings SidebarFolders { get; set; } = new();

        [JsonIgnore]
        public bool IsEmpty =>
            string.IsNullOrEmpty(DisplayName)
            && string.IsNullOrEmpty(BaseBranch)
            && (string.IsNullOrEmpty(PullBehavior) || PullBehavior == DefaultPullBehavior)
            && !IgnoreDirtySubmodules
            && !HealthSuggestionDismissed
            && HistoryGraphWidth <= 0
            && RecentCommitMessages is not { Count: > 0 }
            && AllowedGuardFingerprints is not { Count: > 0 }
            && CommitDrafts is not { Count: > 0 }
            && AmendDrafts is not { Count: > 0 }
            && SidebarFolders is not { IsEmpty: false }
            && ExtensionData is not { Count: > 0 };

        public void AllowGuardFingerprint(string fingerprint) =>
            AllowedGuardFingerprints = [.. (AllowedGuardFingerprints ?? [])
                .Where(item => item != fingerprint)
                .TakeLast(MaxAllowedGuardFingerprints - 1),
                fingerprint];

        public void RememberCommitMessage(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            RecentCommitMessages = (RecentCommitMessages ?? [])
                .Prepend(message)
                .Distinct(StringComparer.Ordinal)
                .Take(10)
                .ToList();
        }
    }

    public sealed class AmendDraftSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public string Text { get; set; } = string.Empty;

        // The commit that the text was typed for.
        public string? Head { get; set; }

        // The box got newer normal text after this draft.
        public bool Superseded { get; set; }
    }

    public sealed class SidebarFolderSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        // Keys of folders whose state differs from the default.
        public List<string> Expanded { get; set; } = [];

        public List<string> Collapsed { get; set; } = [];

        [JsonIgnore]
        public bool IsEmpty =>
            Expanded is not { Count: > 0 }
            && Collapsed is not { Count: > 0 }
            && ExtensionData is not { Count: > 0 };
    }

    public sealed class WindowSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public int? X { get; set; }

        public int? Y { get; set; }

        public double? Width { get; set; }

        public double? Height { get; set; }

        public bool Maximized { get; set; }
    }

    public sealed class LayoutSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public const string DefaultMode = "Bottom";

        public string Mode { get; set; } = DefaultMode;

        public const double DefaultHistoryHeight = 220;

        public double HistoryHeight { get; set; } = DefaultHistoryHeight;

        public const double DefaultFilesWidth = 320;

        public double FilesWidth { get; set; } = DefaultFilesWidth;

        public const double DefaultRightDetailsWidth = 380;

        public double RightDetailsWidth { get; set; } = DefaultRightDetailsWidth;

        public const double DefaultRightFilesHeight = 170;

        public double RightFilesHeight { get; set; } = DefaultRightFilesHeight;

        public const double DefaultOffFilesWidth = 320;

        public double OffFilesWidth { get; set; } = DefaultOffFilesWidth;

        public const double DefaultChangesListWidth = 380;

        public double ChangesListWidth { get; set; } = DefaultChangesListWidth;

        // 0 means that the window picks the height.
        public double CommitHeaderHeight { get; set; }

        public HistoryColumnSettings HistoryColumns { get; set; } = new();

        public sealed class HistoryColumnSettings
        {
            [JsonExtensionData]
            public Dictionary<string, JsonElement>? ExtensionData { get; set; }

            public const double DefaultGraph = 120;

            public double Graph { get; set; } = DefaultGraph;

            public const double DefaultAuthor = 180;

            public double Author { get; set; } = DefaultAuthor;

            public const double DefaultDate = 140;

            public double Date { get; set; } = DefaultDate;

            public const double DefaultCommit = 80;

            public double Commit { get; set; } = DefaultCommit;
        }
    }

    public sealed class SidebarSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public const string DefaultMode = "Pinned";

        public string Mode { get; set; } = DefaultMode;

        public const double DefaultWidth = 260;

        public double Width { get; set; } = DefaultWidth;

        public double ScrollOffset { get; set; }

        public SidebarSectionSettings Sections { get; set; } = new();

        public sealed class SidebarSectionSettings
        {
            [JsonExtensionData]
            public Dictionary<string, JsonElement>? ExtensionData { get; set; }

            public const bool DefaultWorkingCopy = true;

            public bool WorkingCopy { get; set; } = DefaultWorkingCopy;

            public const bool DefaultBranches = true;

            public bool Branches { get; set; } = DefaultBranches;

            public const bool DefaultWorktrees = true;

            public bool Worktrees { get; set; } = DefaultWorktrees;

            public bool Remotes { get; set; }

            public bool Tags { get; set; }

            public bool Stash { get; set; }

            public bool Submodules { get; set; }
        }
    }

    public sealed class UiSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public const string DefaultTheme = "System";

        public string Theme { get; set; } = DefaultTheme;

        public const string DefaultAccent = "System";

        public string Accent { get; set; } = DefaultAccent;

        public string UiFontFamily { get; set; } = string.Empty;

        public const double DefaultUiFontSize = 12;

        public double UiFontSize { get; set; } = DefaultUiFontSize;

        public const string DefaultFontWeight = "Normal";

        public string UiFontWeight { get; set; } = DefaultFontWeight;

        public const string DefaultDiffFontFamily = "Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono";

        public string DiffFontFamily { get; set; } = DefaultDiffFontFamily;

        public const double DefaultDiffFontSize = 13;

        public double DiffFontSize { get; set; } = DefaultDiffFontSize;

        public string DiffFontWeight { get; set; } = DefaultFontWeight;

        public const string DefaultDiffViewMode = "Inline";

        public string DiffViewMode { get; set; } = DefaultDiffViewMode;

        public const string DefaultImageDiffMode = "TwoUp";

        public string ImageDiffMode { get; set; } = DefaultImageDiffMode;

        public bool DiffIgnoreLineEndings { get; set; }

        public bool DiffIgnoreWhitespace { get; set; }

        public bool DiffCompactLineHeight { get; set; }

        public bool ShowFullOutput { get; set; }

        public double BrowserTreeWidth { get; set; }

        public double CommitWindowFilesWidth { get; set; }

        public double CommitWindowHeaderHeight { get; set; }

        public bool BrowserHistoryFirstParent { get; set; }

        public const bool DefaultBranchesAsTree = true;

        public bool BranchesAsTree { get; set; } = DefaultBranchesAsTree;

        public const bool DefaultFilesAsTree = true;

        public bool FilesAsTree { get; set; } = DefaultFilesAsTree;

        public bool HighlightRows { get; set; }

        public const bool DefaultHighlightSyntax = true;

        public bool HighlightSyntax { get; set; } = DefaultHighlightSyntax;

        public const int DefaultSyntaxMaxFileMegabytes = 10;
        public const int MinSyntaxMaxFileMegabytes = 1;
        public const int MaxSyntaxMaxFileMegabytes = 50;

        public int SyntaxMaxFileMegabytes { get; set; } = DefaultSyntaxMaxFileMegabytes;

        public static int ClampSyntaxMaxFileMegabytes(int value) =>
            Math.Clamp(value, MinSyntaxMaxFileMegabytes, MaxSyntaxMaxFileMegabytes);

        public const string DefaultSyntaxThemeLight = "LightPlus";

        public string SyntaxThemeLight { get; set; } = DefaultSyntaxThemeLight;

        public const string DefaultSyntaxThemeDark = "DarkPlus";

        public string SyntaxThemeDark { get; set; } = DefaultSyntaxThemeDark;
    }

    public sealed class FetchSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public const bool DefaultFromAllRemotes = true;

        public bool FromAllRemotes { get; set; } = DefaultFromAllRemotes;

        public const bool DefaultPrune = true;

        public bool Prune { get; set; } = DefaultPrune;

        public const bool DefaultAllTags = true;

        public bool AllTags { get; set; } = DefaultAllTags;

        public bool OverwriteTags { get; set; }
    }

    public sealed class PullSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public const string DefaultRemote = "origin";

        public string Remote { get; set; } = DefaultRemote;

        public const bool DefaultCommitMerged = true;

        public bool CommitMerged { get; set; } = DefaultCommitMerged;

        public bool IncludeMessages { get; set; }

        public bool NoFastForward { get; set; }

        public bool Rebase { get; set; }
    }

    public sealed class PushSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public const string DefaultRemote = "origin";

        public string Remote { get; set; } = DefaultRemote;

        public const bool DefaultTrack = true;

        public bool Track { get; set; } = DefaultTrack;

        public bool AllTags { get; set; }

        public bool Force { get; set; }
    }

    public sealed class CommitSettings
    {
        public const int DefaultGuideColumn = 72;
        public const int MinGuideColumn = 20;
        public const int MaxGuideColumn = 200;

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public const bool DefaultShowColumnGuide = true;

        public bool ShowColumnGuide { get; set; } = DefaultShowColumnGuide;

        public int GuideColumn { get; set; } = DefaultGuideColumn;

        public bool PushAfterCommit { get; set; }

        public static int NormalizeGuideColumn(int value) =>
            value is >= MinGuideColumn and <= MaxGuideColumn ? value : DefaultGuideColumn;
    }

    public sealed class ExternalToolSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public string DiffTool { get; set; } = string.Empty;

        public string DiffPath { get; set; } = string.Empty;

        public string DiffArguments { get; set; } = string.Empty;

        public string MergeTool { get; set; } = string.Empty;

        public string MergePath { get; set; } = string.Empty;

        public string MergeArguments { get; set; } = string.Empty;
    }

    public sealed class SnapshotSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public const int DefaultAutoMinutes = 5;

        public int AutoMinutes { get; set; } = DefaultAutoMinutes;

        public const int DefaultKeepDays = 7;

        public int KeepDays { get; set; } = DefaultKeepDays;

        public const int DefaultKeepCount = 20;

        public int KeepCount { get; set; } = DefaultKeepCount;

        public const int DefaultMaxFileMegabytes = 10;

        public int MaxFileMegabytes { get; set; } = DefaultMaxFileMegabytes;
    }

    public sealed class WorktreeSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public const int DefaultActiveThresholdMinutes = 10;

        public int ActiveThresholdMinutes { get; set; } = DefaultActiveThresholdMinutes;

        public const string DefaultPathTemplate = ".worktrees/{branch}";

        public string PathTemplate { get; set; } = DefaultPathTemplate;

        public const bool DefaultInitSubmodules = true;

        public bool InitSubmodules { get; set; } = DefaultInitSubmodules;

        public bool OpenInVsCode { get; set; }
    }
}
