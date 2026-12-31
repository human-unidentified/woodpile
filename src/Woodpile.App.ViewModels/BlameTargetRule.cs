using Woodpile.Git.Blame;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>What Blame shows for a changed file: a target, or the reason why there is none.</summary>
public static class BlameTargetRule
{
    /// <summary>Stands for the current commit. It is read again each time the file is shown.</summary>
    public const string Head = "HEAD";

    private const string Submodule = "Blame is not available for a submodule.";

    /// <param name="staged">The staged change of the same file, when <paramref name="change"/> is not staged.</param>
    public static (BlameTarget? Target, string? Reason) For(FileChangeItem change, FileChangeItem? staged = null)
    {
        if (change.IsSubmodule)
        {
            return (null, Submodule);
        }

        if (change.Status == FileChangeStatus.Untracked)
        {
            return (null, "The file is not tracked yet.");
        }

        if (change.Status != FileChangeStatus.Deleted)
        {
            return (new BlameTarget(change.Path), null);
        }

        var index = change.IsStaged ? null : staged;
        if (index?.Status is FileChangeStatus.Added or FileChangeStatus.Copied)
        {
            return (null, "The file was never committed.");
        }

        var path = index is { IsRenamed: true, OldPath: { } oldPath } ? oldPath : change.Path;
        return (new BlameTarget(path, Head), null);
    }

    public static (BlameTarget? Target, string? Reason) For(CommitFileItem file, string sha, bool comparing)
    {
        if (file.Kind == TreeEntryKind.Submodule)
        {
            return (null, Submodule);
        }

        if (!file.IsDeleted)
        {
            return (new BlameTarget(file.Path, sha), null);
        }

        return comparing
            ? (null, "The file does not exist in the newer commit.")
            : (new BlameTarget(file.Path, sha + "^"), null);
    }
}
