using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Woodpile.App.ViewModels;

/// <summary>The files next to Blame. It is empty when Blame shows one file only.</summary>
public sealed partial class BlameFilesViewModel : ViewModelBase
{
    private string? _openedPath;
    private string? _currentPath;
    private bool _updating;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItems), nameof(Position))]
    [NotifyCanExecuteChangedFor(nameof(PreviousCommand), nameof(NextCommand))]
    private IReadOnlyList<BlameFileItem> _items = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Position))]
    [NotifyCanExecuteChangedFor(nameof(PreviousCommand), nameof(NextCommand))]
    private BlameFileItem? _selected;

    /// <summary>The user chose another file.</summary>
    public event Action<BlameFileItem>? Chosen;

    /// <summary>True when the files are those of Changes, false when they are those of a commit.</summary>
    public bool FromChanges { get; private set; }

    public bool HasItems => Items.Count > 0;

    public string Position => HasItems ? $"{Index + 1}/{Items.Count}" : string.Empty;

    /// <summary>The file on screen when the user moved away from the file that Blame opened with.</summary>
    public string? MovedTo => _currentPath != _openedPath ? _currentPath : null;

    private int Index => Selected is { } selected ? Items.TakeWhile(item => item != selected).Count() : -1;

    /// <summary>
    /// One row for each path of Changes. Blame reads the file on disk, so the unstaged change wins.
    /// </summary>
    public static IReadOnlyList<BlameFileItem> ForChanges(
        IReadOnlyList<FileChangeItem> staged,
        IReadOnlyList<FileChangeItem> unstaged)
    {
        var index = staged.ToDictionary(change => change.Path, StringComparer.Ordinal);
        return unstaged.Concat(staged)
            .DistinctBy(change => change.Path, StringComparer.Ordinal)
            .OrderBy(change => change.Path, StringComparer.Ordinal)
            .Select(change =>
            {
                var (target, reason) = BlameTargetRule.For(change, index.GetValueOrDefault(change.Path));
                return new BlameFileItem(change.Path, change.Status, target, reason);
            })
            .ToList();
    }

    public static IReadOnlyList<BlameFileItem> ForCommit(IEnumerable<CommitFileItem> files, string sha, bool comparing) =>
        files.Select(file =>
        {
            var (target, reason) = BlameTargetRule.For(file, sha, comparing);
            return new BlameFileItem(file.Path, file.Status, target, reason);
        }).ToList();

    public BlameFileItem? Show(IReadOnlyList<BlameFileItem> items, string path, bool fromChanges)
    {
        FromChanges = fromChanges;
        _openedPath = _currentPath = path;
        Replace(items, items.FirstOrDefault(item => item.Path == path));
        return Selected;
    }

    /// <summary>Takes a new status of Changes. The file on screen stays, also when it left Changes.</summary>
    public void RefreshChanges(IReadOnlyList<FileChangeItem> staged, IReadOnlyList<FileChangeItem> unstaged)
    {
        if (!FromChanges || !HasItems)
        {
            return;
        }

        var items = ForChanges(staged, unstaged).ToList();
        var current = items.FirstOrDefault(item => item.Path == _currentPath);
        if (current is null && Items.FirstOrDefault(item => item.Path == _currentPath) is { } gone)
        {
            var at = items.FindIndex(item => string.CompareOrdinal(item.Path, gone.Path) > 0);
            items.Insert(at < 0 ? items.Count : at, gone);
            current = gone;
        }

        if (!items.SequenceEqual(Items))
        {
            Replace(items, current);
        }
    }

    public void Clear()
    {
        FromChanges = false;
        _openedPath = _currentPath = null;
        Replace([], null);
    }

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private void Previous() => Selected = Items[Index - 1];

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void Next() => Selected = Items[Index + 1];

    private bool CanGoPrevious() => Index > 0;

    private bool CanGoNext() => Index >= 0 && Index < Items.Count - 1;

    private void Replace(IReadOnlyList<BlameFileItem> items, BlameFileItem? selected)
    {
        // The list of the view clears its selection while it takes new items.
        _updating = true;
        Items = items;
        Selected = selected;
        _updating = false;
    }

    partial void OnSelectedChanged(BlameFileItem? value)
    {
        if (!_updating && value is not null && value.Path != _currentPath)
        {
            _currentPath = value.Path;
            Chosen?.Invoke(value);
        }
    }
}
