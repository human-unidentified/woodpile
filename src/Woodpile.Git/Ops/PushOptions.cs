using Woodpile.Platform.Storage;

namespace Woodpile.Git.Ops;

public sealed record PushOptions(
    string Remote,
    string LocalBranch,
    string RemoteBranch,
    bool Track = Settings.PushSettings.DefaultTrack,
    bool PushAllTags = false,
    bool ForcePush = false);
