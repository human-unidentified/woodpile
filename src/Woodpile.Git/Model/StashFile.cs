namespace Woodpile.Git.Model;

/// <param name="Source">The commit that has this version of the file: the stash, or its untracked part.</param>
public sealed record StashFile(string Path, FileChangeStatus Status, string Source);
