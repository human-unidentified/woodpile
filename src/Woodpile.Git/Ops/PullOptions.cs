using Woodpile.Platform.Storage;

namespace Woodpile.Git.Ops;

public sealed record PullOptions(
    string Remote,
    string RemoteBranch,
    bool CommitMerged = Settings.PullSettings.DefaultCommitMerged,
    bool IncludeMessages = false,
    bool NoFastForward = false,
    bool Rebase = false,
    bool FastForwardOnly = false);
