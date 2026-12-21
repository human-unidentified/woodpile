using Woodpile.Core.Model;

namespace Woodpile.App.ViewModels;

public sealed record CommitFileItem(string Path, string? OldPath, string Label, FileChangeStatus Status)
{
    public string DisplayPath => IsRenamed && !string.IsNullOrEmpty(OldPath)
        ? $"{OldPath} -> {Path}"
        : Path;

    public string StatusText => Status switch
    {
        FileChangeStatus.Added => "A",
        FileChangeStatus.Deleted => "D",
        FileChangeStatus.Renamed => "R",
        FileChangeStatus.Copied => "C",
        FileChangeStatus.TypeChanged => "T",
        FileChangeStatus.Unmerged => "U",
        FileChangeStatus.Untracked => "?",
        _ => "M",
    };

    public bool IsAdded => Status is FileChangeStatus.Added or FileChangeStatus.Untracked;

    public bool IsModified => Status is FileChangeStatus.Modified or FileChangeStatus.TypeChanged or FileChangeStatus.Unmerged;

    public bool IsDeleted => Status == FileChangeStatus.Deleted;

    public bool IsRenamed => Status is FileChangeStatus.Renamed or FileChangeStatus.Copied;
}
