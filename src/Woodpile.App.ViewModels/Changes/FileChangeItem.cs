using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public sealed record FileChangeItem(string Path, string? OldPath, FileChangeStatus Status, bool IsStaged)
{
    /// <summary>The old path of an unstaged rename.</summary>
    public string? MovedFrom { get; init; }

    public bool IsSubmodule { get; init; }

    public string DisplayPath => IsRenamed && !string.IsNullOrEmpty(OldPath)
        ? $"{OldPath} -> {Path}"
        : Path;

    public string ToolTipText => $"{DisplayPath}\nDouble-click to open in editor";

    public string Label => $"{StatusText}  {DisplayPath}";

    public string StatusText => FileStatusName.Letter(Status);

    public bool IsAdded => Status is FileChangeStatus.Added or FileChangeStatus.Untracked;

    public bool IsModified => Status is FileChangeStatus.Modified or FileChangeStatus.TypeChanged or FileChangeStatus.Unmerged;

    public bool IsDeleted => Status == FileChangeStatus.Deleted;

    public bool IsRenamed => Status is FileChangeStatus.Renamed or FileChangeStatus.Copied;

    public bool IsInConflict => Status == FileChangeStatus.Unmerged;

    /// <summary>
    /// Git has no content of the file: it is untracked, or only its name is in the index ("git add -N").
    /// </summary>
    public bool IsNewOnDisk => Status == FileChangeStatus.Untracked
        || (!IsStaged && Status is FileChangeStatus.Added or FileChangeStatus.Renamed or FileChangeStatus.Copied);
}
