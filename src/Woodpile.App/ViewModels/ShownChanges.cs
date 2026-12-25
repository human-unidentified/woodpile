using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.App.ViewModels;

/// <summary>
/// The changes that the Changes pane shows, each with its state from before the read. A refresh compares the
/// states, so it reads only what changed.
/// </summary>
internal sealed class ShownChanges
{
    public static readonly ShownChanges None = new(string.Empty, [], null, ChangeStamp.Read);

    private readonly string _repoPath;
    private readonly StampReader _readStamp;
    private readonly IReadOnlyList<FileChangeItem> _changes;
    private readonly Dictionary<FileChangeItem, string?> _versions;
    private readonly Dictionary<FileChangeItem, Entry> _entries = [];
    private readonly Dictionary<FileChangeItem, Entry> _older;

    /// <param name="readStamp"><see cref="ChangeStamp.Read"/>, or a test that holds it back.</param>
    /// <param name="older">What the pane shows now. A file that is still the same gives its lines again.</param>
    public ShownChanges(string repoPath, IReadOnlyList<FileChangeItem> changes, RepoStatus? status, StampReader readStamp, ShownChanges? older = null)
    {
        _repoPath = repoPath;
        _readStamp = readStamp;
        _changes = changes;
        _versions = ReadVersions(changes, status);
        _older = older?._entries ?? [];
    }

    public delegate ChangeStamp StampReader(string fullPath, string? version, bool isStaged, bool followsLink);

    public bool IsFor(IReadOnlyList<FileChangeItem> changes) => _changes.SequenceEqual(changes);

    /// <summary>Call it before the read of the change.</summary>
    public async Task StampAsync(FileChangeItem change, CancellationToken cancellationToken)
    {
        var stamp = await Task.Run(() => ReadStamp(change, _versions), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        _entries[change] = new Entry(stamp);
    }

    /// <summary>The next check reads every file again.</summary>
    public void ForgetStamps()
    {
        foreach (var change in _entries.Keys)
        {
            MarkFailed(change);
        }
    }

    /// <summary>The read failed, so the next refresh tries again.</summary>
    public void MarkFailed(FileChangeItem change)
    {
        if (_entries.TryGetValue(change, out var entry))
        {
            entry.Stamp = entry.Stamp with { IsSettled = false };
        }
    }

    /// <summary>Git gives the id of the content on disk too, so it also tells about a change that the diff hides.</summary>
    public void SetBlob(FileChangeItem change, string? blobId)
    {
        if (_entries.TryGetValue(change, out var entry))
        {
            entry.BlobId = blobId;
        }
    }

    /// <summary>The pane shows only the size of a tracked binary file, not its content. A reload shows the current size.</summary>
    public void MarkBinary(FileChangeItem change)
    {
        if (_entries.TryGetValue(change, out var entry))
        {
            entry.ShowsOnlySize = true;
            entry.AcceptOnReload = true;
        }
    }

    /// <summary>The pane shows the same lines for the change as before this read.</summary>
    public void KeepShown(FileChangeItem change)
    {
        if (_entries.TryGetValue(change, out var entry) && _older.TryGetValue(change, out var older))
        {
            entry.KeepShown(older);
        }
    }

    /// <param name="sources">Its last entry gets the colors source of this file.</param>
    public async Task<List<DiffLine>> ReadLinesAsync(
        FileChangeItem change,
        List<SyntaxFileSource?> sources,
        Func<Task<List<DiffLine>>> read,
        CancellationToken cancellationToken)
    {
        await StampAsync(change, cancellationToken);
        var entry = _entries[change];
        if (_older.TryGetValue(change, out var older) && older.Lines is { } lines && older.Stamp.IsSameAs(entry.Stamp))
        {
            sources[^1] = older.Source;
            entry.Lines = lines;
            entry.KeepShown(older);
        }
        else
        {
            entry.Lines = await read();
            if (older?.Lines?.SequenceEqual(entry.Lines) == true)
            {
                entry.KeepShown(older);
            }
        }

        entry.Source = sources[^1];
        return entry.Lines;
    }

    /// <returns>The new states, or null when all files are the same as on screen.</returns>
    public async Task<IReadOnlyDictionary<FileChangeItem, ChangeStamp>?> ReadChangedAsync(
        RepoStatus? status,
        CancellationToken cancellationToken)
    {
        // Files after the limit of the pane have no entry.
        FileChangeItem[] shown = [.. _entries.Keys];
        var versions = ReadVersions(shown, status);
        var stamps = await Task.Run(() => shown.ToDictionary(change => change, change => ReadStamp(change, versions)), cancellationToken);
        return shown.Length > 0 && shown.All(change => _entries[change].Stamp.IsSameAs(stamps[change])) ? null : stamps;
    }

    /// <summary>The pane shows the same lines for the change in its new state.</summary>
    public void Accept(FileChangeItem change, ChangeStamp stamp, string? blobId)
    {
        var entry = new Entry(stamp) { BlobId = blobId };
        entry.KeepShown(_entries[change]);
        _entries[change] = entry;
    }

    /// <summary>The files that are different on disk from what the pane showed, also when the diff hides the change.</summary>
    public Task<List<(string Path, bool OnlySize)>> FindChangedFilesAsync(IEnumerable<FileChangeItem> changes)
    {
        var shown = changes
            .Where(change => !change.IsStaged && _entries.ContainsKey(change))
            .Select(change => (Change: change, File: _entries[change].ShownFile, OnlySize: _entries[change].ShowsOnlySize))
            .ToList();
        return Task.Run(() => shown
            .Where(item => ReadStamp(item.Change, _versions).File != item.File)
            .Select(item => (item.Change.Path, item.OnlySize))
            .ToList());
    }

    private ChangeStamp ReadStamp(FileChangeItem change, Dictionary<FileChangeItem, string?> versions) =>
        _readStamp(
            Path.Combine(_repoPath, change.Path),
            versions.GetValueOrDefault(change),
            change.IsStaged,
            followsLink: change.Status is '?' or 'U');

    private static Dictionary<FileChangeItem, string?> ReadVersions(IReadOnlyList<FileChangeItem> changes, RepoStatus? status)
    {
        var versions = new Dictionary<FileChangeItem, string?>();
        if (changes.Count == 0)
        {
            return versions;
        }

        var wanted = changes.ToLookup(change => (change.Path, change.IsStaged));
        foreach (var change in status?.Changes ?? [])
        {
            foreach (var item in wanted[(change.Path, change.IsStaged)])
            {
                versions[item] = change.Version;
            }
        }

        return versions;
    }

    private sealed class Entry(ChangeStamp stamp)
    {
        public ChangeStamp Stamp { get; set; } = stamp;

        // Older than the stamp when the file has a new change that the diff hides.
        public FileStamp? ShownFile { get; private set; } = stamp.File;

        public string? BlobId { get; set; }

        public bool ShowsOnlySize { get; set; }

        public bool AcceptOnReload { get; set; }

        public void KeepShown(Entry older)
        {
            ShowsOnlySize |= older.ShowsOnlySize;
            AcceptOnReload |= older.AcceptOnReload;
            // A binary file has no shown lines to keep: the reloaded size is the current state.
            if (AcceptOnReload)
            {
                return;
            }

            if (BlobId != older.BlobId)
            {
                (ShownFile, BlobId) = (older.ShownFile, older.BlobId);
            }
        }

        public List<DiffLine>? Lines { get; set; }

        public SyntaxFileSource? Source { get; set; }
    }
}
