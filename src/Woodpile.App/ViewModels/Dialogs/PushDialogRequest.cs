namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="Ahead">The number of commits to show. Null shows none.</param>
public sealed record PushDialogRequest(
    IReadOnlyList<RemoteItem> Remotes,
    string LocalBranch,
    string RemoteBranch,
    string SelectedRemote,
    bool Track,
    bool PushAllTags,
    int? Ahead);
