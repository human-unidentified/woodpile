namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="ForcePush">The option starts turned on, because a rebase changed commits that the remote has.</param>
/// <param name="Ahead">The number of commits to show. Null shows none.</param>
public sealed record PushDialogRequest(
    IReadOnlyList<RemoteItem> Remotes,
    string LocalBranch,
    string RemoteBranch,
    string SelectedRemote,
    bool Track,
    bool PushAllTags,
    int? Ahead,
    bool ForcePush = false);
