using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels.Dialogs;

/// <param name="ReadKnownBranches">The branches of a remote that the repository already knows.</param>
/// <param name="LoadRemoteBranches">The branches that the remote has now.</param>
/// <param name="Behind">The number of commits to show. Null shows none.</param>
public sealed record PullDialogRequest(
    IReadOnlyList<RemoteItem> Remotes,
    IReadOnlyList<string> RemoteBranches,
    string LocalBranch,
    string Upstream,
    string SelectedRemote,
    string? SelectedRemoteBranch,
    bool CommitMerged,
    bool IncludeMessages,
    bool NoFastForward,
    PullStrategy InitialStrategy,
    Func<string, Task<IReadOnlyList<string>>> ReadKnownBranches,
    Func<string, Task<IReadOnlyList<string>>> LoadRemoteBranches,
    int? Behind);
