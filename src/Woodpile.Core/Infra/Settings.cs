namespace Woodpile.Core.Infra;

public sealed class Settings
{
    public List<string> OpenRepositories { get; set; } = [];

    public string? ActiveRepository { get; set; }

    public List<string> RecentRepositories { get; set; } = [];

    public WindowSettings Window { get; set; } = new();

    public LayoutSettings Layout { get; set; } = new();

    public SidebarSettings Sidebar { get; set; } = new();

    public UiSettings Ui { get; set; } = new();

    public FetchSettings Fetch { get; set; } = new();

    public PullSettings Pull { get; set; } = new();

    public PushSettings Push { get; set; } = new();

    public WorktreeSettings Worktree { get; set; } = new();

    public sealed class WindowSettings
    {
        public int? X { get; set; }

        public int? Y { get; set; }

        public double? Width { get; set; }

        public double? Height { get; set; }

        public bool Maximized { get; set; }
    }

    public sealed class LayoutSettings
    {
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
            public double Graph { get; set; } = 120;

            public double Author { get; set; } = 180;

            public double Date { get; set; } = 140;

            public double Commit { get; set; } = 80;
        }
    }

    public sealed class SidebarSettings
    {
        public string Mode { get; set; } = "Pinned";

        public double Width { get; set; } = 260;

        public double ScrollOffset { get; set; }

        public SidebarSectionSettings Sections { get; set; } = new();

        public sealed class SidebarSectionSettings
        {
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
        public string Theme { get; set; } = "System";

        public bool ShowFullOutput { get; set; }
    }

    public sealed class FetchSettings
    {
        public bool FromAllRemotes { get; set; } = true;

        public bool Prune { get; set; } = true;

        public bool AllTags { get; set; } = true;

        public bool OverwriteTags { get; set; }
    }

    public sealed class PullSettings
    {
        public string Remote { get; set; } = "origin";

        public bool CommitMerged { get; set; } = true;

        public bool IncludeMessages { get; set; }

        public bool NoFastForward { get; set; }

        public bool Rebase { get; set; }
    }

    public sealed class PushSettings
    {
        public string Remote { get; set; } = "origin";

        public bool Track { get; set; } = true;

        public bool AllTags { get; set; }

        public bool Force { get; set; }
    }

    public sealed class WorktreeSettings
    {
        public int ActiveThresholdMinutes { get; set; } = 10;
    }
}
