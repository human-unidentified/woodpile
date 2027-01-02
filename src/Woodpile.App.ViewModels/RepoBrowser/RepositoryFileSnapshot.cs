using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>An immutable file selection captured before any dialog or wait.</summary>
public sealed record RepositoryFileSnapshot(
    string RepoPath,
    string CommitSha,
    string Oid,
    string Path,
    long? Size,
    TreeEntryKind Kind,
    bool IsWorkingCopy = false,
    string? Mode = null)
{
    public bool IsExecutableMode => ExecutableFileRule.IsExecutableMode(Mode);

    public static RepositoryFileSnapshot WorkingCopy(string repoPath, string path) =>
        new(repoPath, string.Empty, string.Empty, path, null, TreeEntryKind.Blob, IsWorkingCopy: true);
}
