namespace Woodpile.Git.Ops;

public sealed record PathHistoryQuery(
    string Revision,
    string Path,
    bool IsFolder,
    bool Follow = true,
    bool FirstParent = false,
    bool IsSubmodule = false);
