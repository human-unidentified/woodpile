using System.ComponentModel;

namespace Woodpile.App.ViewModels;

/// <summary>Says that a sidebar branch points at the selected commit. It is not the list selection.</summary>
// It changes in place: a new item in the list would clear the selection and the focus of the row.
public sealed class SelectedCommitMark(bool isAtSelectedCommit = false) : INotifyPropertyChanged
{
    private bool _isAtSelectedCommit = isAtSelectedCommit;

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsAtSelectedCommit
    {
        get => _isAtSelectedCommit;
        set
        {
            if (_isAtSelectedCommit != value)
            {
                _isAtSelectedCommit = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsAtSelectedCommit)));
            }
        }
    }

    // The mark is view state. It must not change the identity of a row.
    public override bool Equals(object? obj) => obj is SelectedCommitMark;

    public override int GetHashCode() => 0;
}
