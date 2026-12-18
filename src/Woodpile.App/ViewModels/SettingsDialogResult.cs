namespace Woodpile.App.ViewModels;

public sealed record SettingsDialogResult(
    string GitPath,
    string EditorCommand,
    string TerminalCommand,
    int AutoFetchMinutes,
    string Theme,
    string Accent,
    string UiFontFamily,
    double UiFontSize,
    string DiffFontFamily,
    double DiffFontSize,
    string LayoutMode,
    string SidebarMode,
    string RepositoryBaseBranch,
    string RepositoryPullBehavior,
    bool RepositoryIgnoreDirtySubmodules,
    string WorktreePathTemplate,
    int WorktreeActiveThresholdMinutes,
    bool WorktreeInitSubmodules,
    bool WorktreeOpenInVsCode);
