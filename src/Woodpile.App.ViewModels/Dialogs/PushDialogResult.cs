namespace Woodpile.App.ViewModels.Dialogs;

public sealed record PushDialogResult(
    string Remote,
    string LocalBranch,
    string RemoteBranch,
    bool Track,
    bool PushAllTags,
    bool ForcePush);
