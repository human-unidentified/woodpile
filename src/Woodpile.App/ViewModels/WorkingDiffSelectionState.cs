using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

internal sealed class WorkingDiffSelectionState
{
    private DiffFile? _file;
    private IReadOnlyList<(int HunkIndex, int LineIndex)> _map = [];
    private IReadOnlyList<int> _selectedIndexes = [];

    public void Reset(DiffFile? file, IReadOnlyList<(int HunkIndex, int LineIndex)> map)
    {
        _file = file;
        _map = map;
        _selectedIndexes = [];
    }

    public void ClearSelection() => _selectedIndexes = [];

    public int Select(IReadOnlyList<int> flatIndexes, DiffFile? currentFile)
    {
        _selectedIndexes = flatIndexes
            .Where(index => index >= 0 && index < _map.Count)
            .Distinct()
            .OrderBy(index => index)
            .ToList();
        return GetGroups(currentFile).Sum(group => group.LineIndexes.Count);
    }

    public IReadOnlyList<(int HunkIndex, IReadOnlySet<int> LineIndexes)> GetGroups(DiffFile? currentFile)
    {
        if (_file is not { } file
            || !ReferenceEquals(file, currentFile)
            || _map.Count == 0
            || _selectedIndexes.Count == 0)
        {
            return [];
        }

        return DiffSelectionMap.ToHunkGroups(_map, _selectedIndexes, file);
    }
}
