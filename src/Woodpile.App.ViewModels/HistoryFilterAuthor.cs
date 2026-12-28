using CommunityToolkit.Mvvm.ComponentModel;

namespace Woodpile.App.ViewModels;

public sealed class HistoryFilterAuthor : ObservableObject
{
    private bool _isSelected;

    public HistoryFilterAuthor(string name, bool isSelected)
    {
        Name = name;
        _isSelected = isSelected;
    }

    public string Name { get; }

    public string AccessibilityName => $"Include commits by {Name}";

    public string ToolTip => $"Show only commits by {Name}. Dates use the local author date of each commit.";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                SelectionChanged?.Invoke(this, value);
            }
        }
    }

    public event Action<HistoryFilterAuthor, bool>? SelectionChanged;

    internal void SetSelectedSilently(bool value)
    {
        if (_isSelected == value)
        {
            return;
        }

        _isSelected = value;
        OnPropertyChanged(nameof(IsSelected));
    }
}
