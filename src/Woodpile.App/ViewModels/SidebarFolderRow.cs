using System.ComponentModel;

namespace Woodpile.App.ViewModels;

// A class, not a record: a new item in the list would clear the selection and the focus of the row.
public sealed class SidebarFolderRow : INotifyPropertyChanged, ITreeRow
{
    private bool _isExpanded;
    private bool _containsCurrent;

    public SidebarFolderRow(string key, string label, int depth, bool isExpanded, bool containsCurrent)
    {
        Key = key;
        Label = label;
        Depth = depth;
        _isExpanded = isExpanded;
        _containsCurrent = containsCurrent;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Key { get; }

    public string Label { get; }

    public int Depth { get; }

    public string FullName => Key[(Key.IndexOf('/') + 1)..];

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (Set(ref _isExpanded, value, nameof(IsExpanded)))
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ToggleText)));
            }
        }
    }

    public string ToggleText => IsExpanded ? "Collapse" : "Expand";

    public bool ContainsCurrent
    {
        get => _containsCurrent;
        set => Set(ref _containsCurrent, value, nameof(ContainsCurrent));
    }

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
