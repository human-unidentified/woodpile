namespace Woodpile.Core.Ops;

public sealed record PushOptions(
    string Remote,
    string LocalBranch,
    string RemoteBranch,
    bool Track = true,
    bool PushAllTags = false,
    bool ForcePush = false);
