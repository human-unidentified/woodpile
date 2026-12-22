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

    public static bool HasSameContent(DiffFile left, DiffFile right) =>
        left.OldPath == right.OldPath
        && left.NewPath == right.NewPath
        && left.IsBinary == right.IsBinary
        && left.IsNewFile == right.IsNewFile
        && left.IsDeletedFile == right.IsDeletedFile
        && left.IsRenamed == right.IsRenamed
        && left.Hunks.Count == right.Hunks.Count
        && left.Hunks.Zip(right.Hunks).All(pair =>
            pair.First.Header == pair.Second.Header && pair.First.Lines.SequenceEqual(pair.Second.Lines));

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
