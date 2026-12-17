namespace Woodpile.Core.Infra;

public sealed class Settings
{
    public List<string> OpenRepositories { get; set; } = [];

    public string? ActiveRepository { get; set; }

    public List<string> RecentRepositories { get; set; } = [];

    public string Layout { get; set; } = "Bottom";

    public string SidebarMode { get; set; } = "Pinned";

    public bool SidebarWorkingCopyExpanded { get; set; } = true;

    public bool SidebarBranchesExpanded { get; set; } = true;

    public bool SidebarWorktreesExpanded { get; set; } = true;

    public bool SidebarRemotesExpanded { get; set; }

    public bool SidebarTagsExpanded { get; set; }

    public bool SidebarStashExpanded { get; set; }

    public bool SidebarSubmodulesExpanded { get; set; }

    public double SidebarScrollOffset { get; set; }

    public string Theme { get; set; } = "System";

    public double SidebarWidth { get; set; } = 260;

    public double HistoryHeight { get; set; } = 220;

    public double FilesWidth { get; set; } = 320;

    public double RightDetailsWidth { get; set; } = 380;

    public double RightFilesHeight { get; set; } = 170;

    public double ChangesListWidth { get; set; } = 380;

    public double HistoryGraphWidth { get; set; } = 120;

    public double HistoryAuthorWidth { get; set; } = 180;

    public double HistoryDateWidth { get; set; } = 140;

    public double HistoryCommitWidth { get; set; } = 80;

    public int? WindowX { get; set; }

    public int? WindowY { get; set; }

    public double? WindowWidth { get; set; }

    public double? WindowHeight { get; set; }

    public bool WindowMaximized { get; set; }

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
}
