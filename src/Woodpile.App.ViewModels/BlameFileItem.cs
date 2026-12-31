using Woodpile.Git.Blame;
using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>A row of the file list of the Blame page. <see cref="Target"/> or <see cref="Reason"/> is set.</summary>
public sealed record BlameFileItem(string Path, FileChangeStatus Status, BlameTarget? Target, string? Reason)
{
    public string StatusName => FileStatusName.Of(Status);

    public bool IsAdded => Status is FileChangeStatus.Added or FileChangeStatus.Untracked;

    public bool IsModified => Status is FileChangeStatus.Modified or FileChangeStatus.TypeChanged or FileChangeStatus.Unmerged;

    public bool IsDeleted => Status == FileChangeStatus.Deleted;

    public bool IsRenamed => Status is FileChangeStatus.Renamed or FileChangeStatus.Copied;

    public bool IsUntracked => Status == FileChangeStatus.Untracked;

    public bool IsInConflict => Status == FileChangeStatus.Unmerged;

    // Screen readers take the row name from ToString.
    public override string ToString() => $"{StatusName} {Path}";
}
