namespace Woodpile.Core.Model;

public enum FileChangeStatus
{
    Modified,
    Added,
    Deleted,
    Renamed,
    Copied,
    TypeChanged,
    Unmerged,
    Untracked,
}
