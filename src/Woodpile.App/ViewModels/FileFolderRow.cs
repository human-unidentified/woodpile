using System.ComponentModel;

namespace Woodpile.App.ViewModels;

// A class, not a record: a new item in the list would clear the selection and the focus of the row.
public sealed class FileFolderRow(string folderKey, string label, int depth, int fileCount, bool isExpanded, bool? isStaged = null)
    : IExpandableRow
{
    private bool _isExpanded = isExpanded;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string FolderKey { get; } = folderKey;

    // The slash keeps the key apart from a deleted file with the same path.
    public string Key => FolderKey + "/";

    /// <summary>The list of Changes of the row. Null for a row without a check box.</summary>
    public bool? IsStaged { get; } = isStaged;

    public string CheckName => $"{(IsStaged == true ? "Unstage" : "Stage")} folder {FolderKey}";

    public string Label { get; } = label;

    public int Depth { get; } = depth;

    public bool IsFolder => true;

    public int FileCount { get; } = fileCount;

    public string CountText => FileCount == 1 ? "1 file" : $"{FileCount} files";

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
            {
                return;
            }

            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ToggleText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ToggleName)));
        }
    }

    public string ToggleText => IsExpanded ? "Collapse" : "Expand";

    public string ToggleName => $"{ToggleText} {Label}";

    public override string ToString() => $"{Label}, {CountText}";
}
