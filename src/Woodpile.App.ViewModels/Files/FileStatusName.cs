using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>The status letter and name of a file change, for display and screen readers.</summary>
public static class FileStatusName
{
    public static string Letter(FileChangeStatus status) => status switch
    {
        FileChangeStatus.Added => "A",
        FileChangeStatus.Deleted => "D",
        FileChangeStatus.Renamed => "R",
        FileChangeStatus.Copied => "C",
        FileChangeStatus.TypeChanged => "T",
        FileChangeStatus.Unmerged => "U",
        FileChangeStatus.Untracked => "?",
        FileChangeStatus.Modified => "M",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown file change status."),
    };

    public static string Of(FileChangeStatus status) => status switch
    {
        FileChangeStatus.Added => "Added",
        FileChangeStatus.Deleted => "Deleted",
        FileChangeStatus.Renamed => "Renamed",
        FileChangeStatus.Copied => "Copied",
        FileChangeStatus.TypeChanged => "Type changed",
        FileChangeStatus.Unmerged => "Conflict",
        FileChangeStatus.Untracked => "Untracked",
        FileChangeStatus.Modified => "Modified",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown file change status."),
    };
}
