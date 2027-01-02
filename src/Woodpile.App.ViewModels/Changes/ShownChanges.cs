using System.Security.Cryptography;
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
    private readonly Dictionary<FileChangeItem, ChangeStamp> _stampsAhead = [];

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
        if (!_stampsAhead.Remove(change, out var stamp))
        {
            stamp = await Task.Run(() => ReadStamp(change, _versions), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }

        _entries[change] = new Entry(stamp);
    }

    /// <summary>
    /// Call it before one read of several changes. A stamp counts only when <see cref="StampAsync"/> takes it,
    /// so a file that the pane does not show gets no entry.
    /// </summary>
    /// <returns>The changes that need a read: the pane has no lines for their state.</returns>
    public async Task<List<FileChangeItem>> StampAheadAsync(IReadOnlyList<FileChangeItem> changes, CancellationToken cancellationToken)
    {
        var stamps = await Task.Run(() => changes.Select(change => (change, ReadStamp(change, _versions))).ToList(), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var (change, stamp) in stamps)
        {
            _stampsAhead[change] = stamp;
        }

        return
        [
            .. changes.Where(change =>
                !_older.TryGetValue(change, out var older) || older.Lines is null || !older.Stamp.IsSameAs(_stampsAhead[change])),
        ];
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

    // A new file has no git blob id. Its content hash plays that part, so a reload with the same
    // shown lines still tells about a change that the lines do not show.
    internal static string ContentHash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    // A file over the pane limit is not read. Its size and time stand for its content.
    internal static string SizeStamp(FileInfo info) => $"{info.Length}:{info.LastWriteTimeUtc.Ticks}";

    /// <summary>The pane shows only the size of a tracked binary file, not its content. A reload shows the current size.</summary>
    public void MarkBinary(FileChangeItem change, string? blobId)
    {
        if (_entries.TryGetValue(change, out var entry))
        {
            entry.BlobId = blobId;
            entry.ShowsOnlySize = true;
            entry.AcceptOnReload = true;
        }
    }

    /// <summary>The pane shows the picture itself, so a reload of another one accepts the current state.</summary>
    public void MarkImage(FileChangeItem change, ImageComparison image)
    {
        if (image.IsTooLarge)
        {
            MarkBinary(change, blobId: null);
        }
        else if (_entries.TryGetValue(change, out var entry))
        {
            entry.AcceptOnReload = true;
        }
    }

    /// <summary>The pane shows no content of this file, only a size or a placeholder. A new file goes to the bin as it is.</summary>
    public void MarkSizeOnly(FileChangeItem change, string? blobId)
    {
        if (_entries.TryGetValue(change, out var entry))
        {
            entry.BlobId = blobId;
            entry.ShowsOnlySize = true;
        }
    }

    /// <summary>
    /// The pane shows the lines of a new file with one kind of line ending. An ending change is not in the lines.
    /// The hash of the shown text tells a later ending-only change from a content change.
    /// </summary>
    public void SetNormalizedText(FileChangeItem change, string normalizedText)
    {
        if (_entries.TryGetValue(change, out var entry))
        {
            entry.ShowsNormalizedText = true;
            entry.NormalizedHash = TextHash(normalizedText);
        }
    }

    private static string TextHash(string text) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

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
    public Task<List<(string Path, bool OnlySize, bool LineEndingOnly)>> FindChangedFilesAsync(IEnumerable<FileChangeItem> changes)
    {
        var shown = changes
            .Where(change => !change.IsStaged && _entries.ContainsKey(change))
            .Select(change => (Change: change, File: _entries[change].ShownFile, OnlySize: _entries[change].ShowsOnlySize, NormalizedHash: _entries[change].NormalizedHash))
            .ToList();
        return Task.Run(() => shown
            .Where(item => ReadStamp(item.Change, _versions).File != item.File)
            .Select(item => (item.Change.Path, item.OnlySize, LineEndingOnly: item.NormalizedHash is not null && IsLineEndingOnly(item.Change, item.NormalizedHash)))
            .ToList());
    }

    // The shown text and the text on disk are the same after the line endings are made equal.
    private bool IsLineEndingOnly(FileChangeItem change, string normalizedHash)
    {
        try
        {
            var file = TextFileReader.Read(Path.Combine(_repoPath, change.Path));
            return file.Kind == TextFileKind.Text && TextHash(file.Text) == normalizedHash;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private ChangeStamp ReadStamp(FileChangeItem change, Dictionary<FileChangeItem, string?> versions) =>
        _readStamp(
            Path.Combine(_repoPath, change.Path),
            versions.GetValueOrDefault(change),
            change.IsStaged,
            followsLink: change.Status is FileChangeStatus.Untracked or FileChangeStatus.Unmerged);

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

        public bool ShowsNormalizedText { get; set; }

        public string? NormalizedHash { get; set; }

        public bool AcceptOnReload { get; set; }

        public void KeepShown(Entry older)
        {
            ShowsOnlySize |= older.ShowsOnlySize;
            ShowsNormalizedText |= older.ShowsNormalizedText;
            NormalizedHash ??= older.NormalizedHash;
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
