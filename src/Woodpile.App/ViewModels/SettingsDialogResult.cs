namespace Woodpile.App.ViewModels;

public sealed record SettingsDialogResult(
    string GitPath,
    string EditorCommand,
    string TerminalCommand,
    int AutoFetchMinutes,
    string Theme,
    string Accent,
    FontSelection UiFont,
    FontSelection DiffFont,
    string LayoutMode,
    string SidebarMode,
    string RepositoryDisplayName,
    string RepositoryBaseBranch,
    string RepositoryPullBehavior,
    bool RepositoryIgnoreDirtySubmodules,
    string WorktreePathTemplate,
    int WorktreeActiveThresholdMinutes,
    bool WorktreeInitSubmodules,
    bool WorktreeOpenInVsCode)
{
    public string Page { get; init; } = "General";

    public bool ShowCommitGuide { get; init; } = true;

    public int CommitGuideColumn { get; init; } = 72;
}
