using Woodpile.App.ViewModels.Syntax;
using Woodpile.Platform.Tools;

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
    string RepositoryDisplayName,
    string RepositoryBaseBranch,
    PullBehavior RepositoryPullBehavior,
    bool RepositoryIgnoreDirtySubmodules,
    string WorktreePathTemplate,
    int WorktreeActiveThresholdMinutes,
    bool WorktreeInitSubmodules,
    bool WorktreeOpenInVsCode)
{
    public string Page { get; init; } = "General";

    public required bool ShowCommitGuide { get; init; }

    public required int CommitGuideColumn { get; init; }

    public ExternalToolChoice DiffTool { get; init; } = ExternalToolChoice.None;

    public ExternalToolChoice MergeTool { get; init; } = ExternalToolChoice.None;

    public required bool BranchesAsTree { get; init; }

    public required bool FilesAsTree { get; init; }

    public required bool HighlightRows { get; init; }

    public required SnapshotPreferences Snapshots { get; init; }

    public required bool ConfirmClose { get; init; }

    public required bool ConfirmCloseTab { get; init; }

    public required SyntaxPreferences Syntax { get; init; }
}
