using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;

namespace Woodpile.App.ViewModels;

/// <summary>The diffs of several changed files from a few git calls. A file that it cannot answer is read alone.</summary>
internal sealed class WorkingDiffBatch
{
    // Windows limits a command line to 32767 characters.
    private const int MaxPathCharacters = 20000;

    private readonly HashSet<string> _submodules;
    private readonly HashSet<FileChangeItem> _asked;
    private readonly Dictionary<FileChangeItem, (IReadOnlyList<DiffFile> Files, bool Hidden)> _diffs = [];

    private WorkingDiffBatch(IReadOnlyList<FileChangeItem> changes, HashSet<string> submodules)
    {
        _asked = [.. changes];
        _submodules = submodules;
    }

    /// <summary>Null when the batch does not know the file.</summary>
    public bool? IsSubmodule(FileChangeItem change) => _asked.Contains(change) ? _submodules.Contains(change.Path) : null;

    public (IReadOnlyList<DiffFile> Files, bool Hidden)? Find(FileChangeItem change) =>
        _diffs.TryGetValue(change, out var diff) ? diff : null;

    /// <returns>
    /// Null when there is nothing to read together, or git failed. Then the read of each file reports its own error.
    /// </returns>
    public static async Task<WorkingDiffBatch?> ReadAsync(
        RepoSession session,
        IReadOnlyList<FileChangeItem> shown,
        ShownChanges loading,
        DiffWhitespace whitespace,
        int? maxFileBytes,
        CancellationToken cancellationToken)
    {
        // Untracked and unmerged files are read from disk, and a picture has its own read.
        var tracked = shown
            .Where(change => (change.IsStaged || change.Status != FileChangeStatus.Untracked)
                && change.Status != FileChangeStatus.Unmerged
                && !ImagePreviewReader.IsImagePath(change.Path))
            .ToList();
        var changes = await loading.StampAheadAsync(tracked, cancellationToken);
        if (changes.Count < 2)
        {
            return null;
        }

        try
        {
            var submoduleOps = new SubmoduleOps(session.Runner);
            var submodules = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in SplitByLength(changes))
            {
                submodules.UnionWith(await submoduleOps.ReadSubmodulePathsAsync(
                    session.RepoPath, [.. group.Select(change => change.Path)], cancellationToken));
            }

            var batch = new WorkingDiffBatch(changes, submodules);
            var files = changes.Where(change => !submodules.Contains(change.Path));
            // Without a rename, "-M" could pair two files that the status shows as deleted and added.
            foreach (var group in files.GroupBy(change => (change.IsStaged, IsRename: change.OldPath is not null)))
            {
                foreach (var part in SplitByLength(group))
                {
                    await batch.ReadGroupAsync(session, part, group.Key.IsStaged, group.Key.IsRename, whitespace, maxFileBytes, cancellationToken);
                }
            }

            return batch;
        }
        catch (Exception exception) when (exception is GitException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task ReadGroupAsync(
        RepoSession session,
        IReadOnlyList<FileChangeItem> changes,
        bool staged,
        bool renames,
        DiffWhitespace whitespace,
        int? maxFileBytes,
        CancellationToken cancellationToken)
    {
        Task<IReadOnlyList<DiffFile>> ReadAsync(IReadOnlyList<FileChangeItem> wanted, DiffWhitespace mode) =>
            session.ReadWorkingDiffOfManyAsync(
                [.. wanted.SelectMany(PathsOf)], staged, renames, mode, maxFileBytes, cancellationToken);

        var visible = await ReadAsync(changes, whitespace);
        // The same rule as for one file: such a file needs the exact diff to tell whether changes are hidden.
        var unclear = whitespace == DiffWhitespace.Exact
            ? []
            : changes.Where(change => Select(visible, change).All(WhitespaceDiff.CanHide)).ToList();
        var exact = unclear.Count > 0 ? await ReadAsync(unclear, DiffWhitespace.Exact) : [];
        foreach (var change in changes)
        {
            var diff = await WhitespaceDiff.ReadAsync(
                whitespace, mode => Task.FromResult(Select(mode == whitespace ? visible : exact, change)));
            if (diff.Files.Count > 0)
            {
                _diffs[change] = diff;
            }
        }
    }

    private static IReadOnlyList<DiffFile> Select(IReadOnlyList<DiffFile> files, FileChangeItem change) =>
        [.. files.Where(file =>
            string.Equals(file.NewPath.Length > 0 ? file.NewPath : file.OldPath, change.Path, StringComparison.Ordinal)
            && (change.OldPath is null || string.Equals(file.OldPath, change.OldPath, StringComparison.Ordinal)))];

    private static IEnumerable<string> PathsOf(FileChangeItem change) =>
        change.OldPath is { } oldPath ? [oldPath, change.Path] : [change.Path];

    private static IEnumerable<List<FileChangeItem>> SplitByLength(IEnumerable<FileChangeItem> changes)
    {
        var part = new List<FileChangeItem>();
        var length = 0;
        foreach (var change in changes)
        {
            var added = PathsOf(change).Sum(path => path.Length + 3);
            if (part.Count > 0 && length + added > MaxPathCharacters)
            {
                yield return part;
                part = [];
                length = 0;
            }

            part.Add(change);
            length += added;
        }

        if (part.Count > 0)
        {
            yield return part;
        }
    }
}
