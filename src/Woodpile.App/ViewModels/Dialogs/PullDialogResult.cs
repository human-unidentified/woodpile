namespace Woodpile.App.ViewModels.Dialogs;

public sealed record PullDialogResult(
    string Remote,
    string RemoteBranch,
    bool CommitMerged,
    bool IncludeMessages,
    bool NoFastForward,
    bool Rebase,
    bool FastForwardOnly);
