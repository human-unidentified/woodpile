using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public sealed class ChangeFileRow(FileChangeItem file, string label, int depth, bool isInTree) : IFileRow
{
    public FileChangeItem File { get; } = file;

    public string Key => File.Path;

    public int Depth { get; } = depth;

    public bool IsInTree { get; } = isInTree;

    public string Text => IsInTree ? label : File.DisplayPath;

    public string Tooltip
    {
        get
        {
            if (!IsInTree)
            {
                return File.ToolTipText;
            }

            if (!File.IsRenamed || string.IsNullOrEmpty(File.OldPath))
            {
                return File.Path;
            }

            var verb = File.Status == FileChangeStatus.Copied ? "Copied" : "Renamed";
            return $"{File.Path}{Environment.NewLine}{verb} from {File.OldPath}";
        }
    }

    public bool? IsStaged => File.IsStaged;

    public string CheckName => $"{(File.IsStaged ? "Unstage" : "Stage")} {File.Path}";

    public string StatusName => FileStatusName.Of(File.Status);

    public bool IsAdded => File.IsAdded;

    public bool IsModified => File.IsModified;

    public bool IsDeleted => File.IsDeleted;

    public bool IsRenamed => File.IsRenamed;

    public bool IsUntracked => File.Status == FileChangeStatus.Untracked;

    public bool IsInConflict => File.IsInConflict;

    // Screen readers take the row name from ToString.
    public override string ToString() => $"{StatusName} {Text}";
}
