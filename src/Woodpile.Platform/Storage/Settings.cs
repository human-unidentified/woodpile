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

    public LayoutSettings Layout { get; set; } = new();

    public SidebarSettings Sidebar { get; set; } = new();

    public UiSettings Ui { get; set; } = new();

    public FetchSettings Fetch { get; set; } = new();

    public PullSettings Pull { get; set; } = new();

    public PushSettings Push { get; set; } = new();

    public CommitSettings Commit { get; set; } = new();

    public WorktreeSettings Worktree { get; set; } = new();

    public ExternalToolSettings ExternalTools { get; set; } = new();

    public Dictionary<string, RepositorySettings> Repositories { get; set; } = new();

    public sealed class GeneralSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public string GitPath { get; set; } = string.Empty;

        public string EditorCommand { get; set; } = "code";

        public string TerminalCommand { get; set; } = string.Empty;

        public int AutoFetchMinutes { get; set; } = 10;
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

        public Dictionary<string, string> CommitDrafts { get; set; } = new();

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
            && CommitDrafts is not { Count: > 0 }
            && SidebarFolders is not { IsEmpty: false }
            && ExtensionData is not { Count: > 0 };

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

        public string Mode { get; set; } = "Bottom";

        public double HistoryHeight { get; set; } = 220;

        public double FilesWidth { get; set; } = 320;

        public double RightDetailsWidth { get; set; } = 380;

        public double RightFilesHeight { get; set; } = 170;

        public double OffFilesWidth { get; set; } = 320;

        public double ChangesListWidth { get; set; } = 380;

        public HistoryColumnSettings HistoryColumns { get; set; } = new();

        public sealed class HistoryColumnSettings
        {
            [JsonExtensionData]
            public Dictionary<string, JsonElement>? ExtensionData { get; set; }

            public double Graph { get; set; } = 120;

            public double Author { get; set; } = 180;

            public double Date { get; set; } = 140;

            public double Commit { get; set; } = 80;
        }
    }

    public sealed class SidebarSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public string Mode { get; set; } = "Pinned";

        public double Width { get; set; } = 260;

        public double ScrollOffset { get; set; }

        public SidebarSectionSettings Sections { get; set; } = new();

        public sealed class SidebarSectionSettings
        {
            [JsonExtensionData]
            public Dictionary<string, JsonElement>? ExtensionData { get; set; }

            public bool WorkingCopy { get; set; } = true;

            public bool Branches { get; set; } = true;

            public bool Worktrees { get; set; } = true;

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

        public string Theme { get; set; } = "System";

        public string Accent { get; set; } = "System";

        public string UiFontFamily { get; set; } = string.Empty;

        public double UiFontSize { get; set; } = 12;

        public string UiFontWeight { get; set; } = "Normal";

        public string DiffFontFamily { get; set; } = "Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono";

        public double DiffFontSize { get; set; } = 13;

        public string DiffFontWeight { get; set; } = "Normal";

        public string DiffViewMode { get; set; } = "Inline";

        public bool ShowFullOutput { get; set; }

        public double BrowserTreeWidth { get; set; }

        public bool BranchesAsTree { get; set; } = true;

        public bool FilesAsTree { get; set; } = true;

        public bool HighlightRows { get; set; } = true;
    }

    public sealed class FetchSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public bool FromAllRemotes { get; set; } = true;

        public bool Prune { get; set; } = true;

        public bool AllTags { get; set; } = true;

        public bool OverwriteTags { get; set; }
    }

    public sealed class PullSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public string Remote { get; set; } = "origin";

        public bool CommitMerged { get; set; } = true;

        public bool IncludeMessages { get; set; }

        public bool NoFastForward { get; set; }

        public bool Rebase { get; set; }
    }

    public sealed class PushSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public string Remote { get; set; } = "origin";

        public bool Track { get; set; } = true;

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

        public bool ShowColumnGuide { get; set; } = true;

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

    public sealed class WorktreeSettings
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        public int ActiveThresholdMinutes { get; set; } = 10;

        public string PathTemplate { get; set; } = ".worktrees/{branch}";

        public bool InitSubmodules { get; set; } = true;

        public bool OpenInVsCode { get; set; }
    }
}
