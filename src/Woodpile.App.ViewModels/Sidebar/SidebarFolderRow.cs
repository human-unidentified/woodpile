using System.ComponentModel;

namespace Woodpile.App.ViewModels;

// A class, not a record: a new item in the list would clear the selection and the focus of the row.
public sealed class SidebarFolderRow : IExpandableRow
{
    private bool _isExpanded;
    private bool _containsCurrent;

    public SidebarFolderRow(SidebarFolderKey folderKey, string label, int depth, bool isExpanded, bool containsCurrent)
    {
        FolderKey = folderKey;
        Label = label;
        Depth = depth;
        _isExpanded = isExpanded;
        _containsCurrent = containsCurrent;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public SidebarFolderKey FolderKey { get; }

    public string Key => FolderKey.Format();

    public string Label { get; }

    public int Depth { get; }

    public bool IsFolder => true;

    public string FullName => FolderKey.Path;

    public string Tooltip => FullName;

    public string AccessibleName => ContainsCurrent ? $"{FullName}, contains current branch" : FullName;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (Set(ref _isExpanded, value, nameof(IsExpanded)))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ToggleText)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ToggleName)));
            }
        }
    }

    public string ToggleText => IsExpanded ? "Collapse" : "Expand";

    public string ToggleName => $"{ToggleText} {Label}";

    public bool ContainsCurrent
    {
        get => _containsCurrent;
        set
        {
            if (Set(ref _containsCurrent, value, nameof(ContainsCurrent)))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AccessibleName)));
            }
        }
    }

    // Screen readers take the row name from ToString.
    public override string ToString() => Label;

    private bool Set(ref bool field, bool value, string name)
    {
        if (field == value)
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}
