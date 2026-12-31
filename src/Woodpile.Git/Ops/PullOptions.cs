using Woodpile.Platform.Storage;

namespace Woodpile.Git.Ops;

/// <param name="Remote">Null, together with the branch, pulls from the upstream of the current branch.</param>
/// <param name="ExpectedUpstream">The upstream commit of the question before a rebase. The pull stops when the fetched
/// upstream does not contain it.</param>
public sealed record PullOptions(
    string? Remote = null,
    string? RemoteBranch = null,
    bool CommitMerged = Settings.PullSettings.DefaultCommitMerged,
    bool IncludeMessages = false,
    bool NoFastForward = false,
    bool Rebase = false,
    bool FastForwardOnly = false,
    string? ExpectedUpstream = null);
