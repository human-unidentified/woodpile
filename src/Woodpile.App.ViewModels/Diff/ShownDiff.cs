using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

public sealed record ShownDiff(
    FileChangeItem Change,
    DiffFile File,
    IReadOnlyList<(int HunkIndex, IReadOnlySet<int> LineIndexes)> SelectedLines);
