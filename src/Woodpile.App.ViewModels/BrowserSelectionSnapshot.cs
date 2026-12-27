using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public sealed record BrowserSelectionSnapshot(
    string RepoPath,
    string CommitSha,
    string Path,
    TreeEntryKind Kind,
    int Generation);
