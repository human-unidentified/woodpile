namespace Woodpile.App.Views;

public sealed record PushDialogResult(
    string Remote,
    string LocalBranch,
    string RemoteBranch,
    bool Track,
    bool PushAllTags,
    bool ForcePush);
