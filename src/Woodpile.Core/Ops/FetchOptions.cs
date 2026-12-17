namespace Woodpile.Core.Ops;

public sealed record FetchOptions(
    bool AllRemotes = true,
    bool Prune = true,
    bool Tags = true,
    bool ForceTags = false,
    string? RemoteName = null);
