namespace Woodpile.Core.Ops;

public sealed record PullOptions(
    string Remote,
    string RemoteBranch,
    bool CommitMerged = true,
    bool IncludeMessages = false,
    bool NoFastForward = false,
    bool Rebase = false,
    bool FastForwardOnly = false);
