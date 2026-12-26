using Woodpile.Platform.Storage;

namespace Woodpile.Git.Ops;

/// <param name="Remote">Null, together with the branch, pulls from the upstream of the current branch.</param>
public sealed record PullOptions(
    string? Remote = null,
    string? RemoteBranch = null,
    bool CommitMerged = Settings.PullSettings.DefaultCommitMerged,
    bool IncludeMessages = false,
    bool NoFastForward = false,
    bool Rebase = false,
    bool FastForwardOnly = false);
