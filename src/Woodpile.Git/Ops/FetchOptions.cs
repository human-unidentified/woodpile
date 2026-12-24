using Woodpile.Platform.Storage;

namespace Woodpile.Git.Ops;

public sealed record FetchOptions(
    bool AllRemotes = Settings.FetchSettings.DefaultFromAllRemotes,
    bool Prune = Settings.FetchSettings.DefaultPrune,
    bool Tags = Settings.FetchSettings.DefaultAllTags,
    bool ForceTags = false,
    string? RemoteName = null);
