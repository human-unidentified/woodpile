using System.Security.Cryptography;
using System.Text;
using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

/// <summary>
/// Owns the temporary copies that Open writes under <c>cache/opened</c>. Each owned copy is a GUID folder with a
/// <c>payload</c> folder and a metadata sidecar. A root ownership index lists copy IDs and tokens, and cleanup
/// verifies both payload and metadata object ids, hashes and times before deleting either file.
/// </summary>
public sealed class OpenedCopyStore
{
    public const int DefaultMaxCopies = 20;
    public const long DefaultMaxBytes = 200L * 1024 * 1024;
    public static readonly TimeSpan DefaultMaxAge = TimeSpan.FromDays(7);
    public static readonly TimeSpan DefaultLaunchGrace = TimeSpan.FromMinutes(10);
    public const string MetadataName = ".woodpile-open.meta";
    public const string PayloadFolderName = "payload";
    public const string IndexName = ".woodpile-owned";

    private readonly string _cacheDirectory;
    private readonly int _maxCopies;
    private readonly long _maxBytes;
    private readonly TimeSpan _maxAge;
    private readonly TimeSpan _launchGrace;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private readonly HashSet<string> _pending;
    private readonly Dictionary<string, DateTimeOffset> _launched;
    private readonly StringComparer _pathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public OpenedCopyStore(AppPaths paths) : this(paths.CacheDirectory)
    {
    }

    public OpenedCopyStore(
        string cacheDirectory,
        int maxCopies = DefaultMaxCopies,
        long maxBytes = DefaultMaxBytes,
        TimeSpan? maxAge = null,
        Func<DateTimeOffset>? clock = null,
        TimeSpan? launchGrace = null)
    {
        _cacheDirectory = cacheDirectory;
        _maxCopies = maxCopies;
        _maxBytes = maxBytes;
        _maxAge = maxAge ?? DefaultMaxAge;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _launchGrace = launchGrace ?? DefaultLaunchGrace;
        _pending = new HashSet<string>(_pathComparer);
        _launched = new Dictionary<string, DateTimeOffset>(_pathComparer);
    }

    public string OpenedRoot => Path.Combine(_cacheDirectory, "opened");

    internal DateTimeOffset ClockNow => _clock();

    internal Func<CancellationToken, Task>? BeforeMetadataWriteForTests { get; set; }

    internal Func<OpenedCopyFile, CancellationToken, Task>? AfterMetadataWriteForTests { get; set; }

    /// <summary>Creates a new empty GUID folder under the verified opened copies root.</summary>
    public string CreateCopyFolder()
    {
        var root = EnsureOpenedRoot();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
            if (Directory.Exists(folder) || File.Exists(folder))
            {
                continue;
            }

            Directory.CreateDirectory(folder);
            var check = RepositoryPathSafety.CheckExistingDirectory(folder);
            if (!check.IsSafe)
            {
                throw new IOException(check.Reason ?? "The opened copy folder is not available.");
            }

            return folder;
        }

        throw new IOException("Could not create a folder for the opened file.");
    }

    /// <summary>Creates the payload folder in a folder from <see cref="CreateCopyFolder"/> and returns it.</summary>
    public string CreatePayloadDirectory(string folder)
    {
        if (!TryGetOwnedFolderGuid(folder, out _))
        {
            throw new IOException("The opened copy folder is not available.");
        }

        var folderCheck = RepositoryPathSafety.CheckExistingDirectory(folder);
        if (!folderCheck.IsSafe)
        {
            throw new IOException(folderCheck.Reason ?? "The opened copy folder is not available.");
        }

        var payloadDirectory = Path.Combine(folder, PayloadFolderName);
        Directory.CreateDirectory(payloadDirectory);
        var payloadCheck = RepositoryPathSafety.CheckExistingDirectory(payloadDirectory);
        if (!payloadCheck.IsSafe)
        {
            throw new IOException(payloadCheck.Reason ?? "The opened copy payload folder is not available.");
        }

        return payloadDirectory;
    }

    /// <summary>
    /// Opens a new payload file exclusively with CreateNew under the verified payload folder. It never overwrites
    /// an existing file and proves the opened handle is still the file at that path before the caller writes.
    /// </summary>
    public FileStream OpenNewPayload(string folder, string safeName, out string payloadPath)
    {
        if (!TryGetOwnedFolderGuid(folder, out _)
            || string.IsNullOrEmpty(safeName) || safeName is "." or ".."
            || safeName.Contains('/') || safeName.Contains('\\')
            || !string.Equals(Path.GetFileName(safeName), safeName, StringComparison.Ordinal))
        {
            throw new IOException("The opened copy name is not valid.");
        }

        var payloadDirectory = Path.Combine(folder, PayloadFolderName);
        var folderCheck = RepositoryPathSafety.CheckExistingDirectory(folder);
        if (!folderCheck.IsSafe)
        {
            throw new IOException("The opened copy payload folder is not available.");
        }

        Directory.CreateDirectory(payloadDirectory);
        var payloadCheck = RepositoryPathSafety.CheckExistingDirectory(payloadDirectory);
        if (!payloadCheck.IsSafe)
        {
            throw new IOException("The opened copy payload folder is not available.");
        }

        payloadPath = Path.Combine(payloadDirectory, safeName);
        using var payloadDirectoryPin = FileSystemIdentity.OpenDirectoryPin(payloadDirectory, out var payloadDirectoryId);
        if (payloadDirectoryPin is null)
        {
            throw new IOException("The opened copy payload folder is not available.");
        }

        var stream = new FileStream(
            payloadPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 81920, useAsync: true);
        try
        {
            if (!FileSystemIdentity.TryGetHandleInfo(stream.SafeFileHandle, out var handleInfo)
                || !handleInfo.IsRegular)
            {
                throw new IOException("The opened copy is not a regular file.");
            }

            var targetCheck = RepositoryPathSafety.CheckSaveTarget(payloadPath);
            if (!targetCheck.IsValid || !targetCheck.Exists
                || !FileSystemIdentity.TryGetPathRegularInfo(payloadPath, out var pathInfo)
                || !string.Equals(pathInfo.ObjectId, handleInfo.ObjectId, StringComparison.Ordinal)
                || !FileSystemIdentity.TryGetDirectoryObjectId(payloadDirectory, out var currentDirectory)
                || !string.Equals(currentDirectory, payloadDirectoryId, StringComparison.Ordinal))
            {
                throw new IOException("The opened copy folder changed while saving.");
            }

            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>Protects a copy folder from cleanup while it is written, confirmed and launched.</summary>
    public OpenedCopyLease TrackPending(string folder)
    {
        var key = NormalizePath(folder);
        lock (_gate)
        {
            _pending.Add(key);
        }

        return new OpenedCopyLease(this, key);
    }

    internal void MarkLaunched(string folder, DateTimeOffset launchedAt)
    {
        lock (_gate)
        {
            _pending.Remove(folder);
            _launched[folder] = launchedAt;
        }
    }

    internal void ReleasePending(string folder)
    {
        lock (_gate)
        {
            _pending.Remove(folder);
        }
    }

    /// <summary>Records the payload identity read from its open handle and creates the metadata sidecar.</summary>
    public OpenedCopyFile TrackPayload(string folder, string payloadPath, FileContentIdentity payload)
    {
        if (!TryGetOwnedFolderGuid(folder, out var folderGuid))
        {
            throw new IOException("The opened copy folder is not available.");
        }

        var folderCheck = RepositoryPathSafety.CheckExistingDirectory(folder);
        var payloadDirectory = Path.Combine(folder, PayloadFolderName);
        var payloadDirectoryCheck = RepositoryPathSafety.CheckExistingDirectory(payloadDirectory);
        if (!folderCheck.IsSafe || !payloadDirectoryCheck.IsSafe
            || !_pathComparer.Equals(Path.GetDirectoryName(payloadPath), payloadDirectory)
            || string.IsNullOrEmpty(Path.GetFileName(payloadPath))
            || payload.ObjectId is null)
        {
            throw new IOException("The opened copy file is not available.");
        }

        var check = RepositoryPathSafety.CheckSaveTarget(payloadPath);
        if (!check.IsValid || !check.Exists
            || !FileSystemIdentity.TryGetPathRegularInfo(payloadPath, out var info)
            || !string.Equals(info.ObjectId, payload.ObjectId, StringComparison.Ordinal)
            || info.Length != payload.Length
            || info.LastWriteUtc != payload.LastWriteTimeUtc
            || info.CreationUtc != payload.CreationTimeUtc)
        {
            throw new IOException("The opened copy file changed while it was written.");
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        return new OpenedCopyFile(
            folder, payloadPath, Path.Combine(folder, MetadataName), payload, Metadata: null, Token: token);
    }

    /// <summary>Records the identity of a payload file read from the path, for tests and simple callers.</summary>
    public async Task<OpenedCopyFile> TrackPayloadAsync(
        string folder,
        string payloadPath,
        CancellationToken cancellationToken = default)
    {
        var payload = await FileContentIdentity.ReadAsync(payloadPath, cancellationToken);
        return TrackPayload(folder, payloadPath, payload);
    }

    public async Task<OpenedCopyFile> WriteMetadataAsync(
        OpenedCopyFile copy,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetOwnedFolderGuid(copy.Folder, out var folderGuid)
            || !_pathComparer.Equals(copy.PayloadPath, Path.Combine(copy.Folder, PayloadFolderName, Path.GetFileName(copy.PayloadPath)))
            || !_pathComparer.Equals(copy.MetadataPath, Path.Combine(copy.Folder, MetadataName))
            || copy.Payload.ObjectId is null)
        {
            throw new IOException("The opened copy folder is not available.");
        }

        var folderCheck = RepositoryPathSafety.CheckExistingDirectory(copy.Folder);
        var payloadDirectoryCheck = RepositoryPathSafety.CheckExistingDirectory(Path.Combine(copy.Folder, PayloadFolderName));
        if (!folderCheck.IsSafe || !payloadDirectoryCheck.IsSafe)
        {
            throw new IOException("The opened copy folder is not available.");
        }

        if (!FileSystemIdentity.TryGetPathRegularInfo(copy.PayloadPath, out var currentPayload)
            || !string.Equals(currentPayload.ObjectId, copy.Payload.ObjectId, StringComparison.Ordinal)
            || currentPayload.Length != copy.Payload.Length
            || currentPayload.LastWriteUtc != copy.Payload.LastWriteTimeUtc
            || currentPayload.CreationUtc != copy.Payload.CreationTimeUtc)
        {
            throw new IOException("The opened copy file changed before its metadata was written.");
        }

        var token = string.IsNullOrEmpty(copy.Token)
            ? Convert.ToHexString(RandomNumberGenerator.GetBytes(16))
            : copy.Token;
        var payloadName = Path.GetFileName(copy.PayloadPath);
        var text = string.Join(
            '\n',
            "version=3",
            $"folder={folderGuid}",
            $"token={token}",
            $"name={Convert.ToBase64String(Encoding.UTF8.GetBytes(payloadName))}",
            $"length={copy.Payload.Length}",
            $"lastWriteUtcTicks={copy.Payload.LastWriteTimeUtc.Ticks}",
            $"creationUtcTicks={copy.Payload.CreationTimeUtc.Ticks}",
            $"sha256={copy.Payload.Sha256}",
            string.Empty);
        var bytes = new UTF8Encoding(false).GetBytes(text);
        using var folderPin = FileSystemIdentity.OpenDirectoryPin(copy.Folder, out var folderObjectId);
        if (folderPin is null)
        {
            throw new IOException("Could not verify the opened copy folder.");
        }

        FileStream? metadataStream = null;
        string? metadataObjectId = null;
        FileContentIdentity? metadataIdentity = null;
        try
        {
            metadataStream = new FileStream(
                copy.MetadataPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 4096, useAsync: true);
            if (!FileSystemIdentity.TryGetHandleInfo(metadataStream.SafeFileHandle, out var openMetadata)
                || !openMetadata.IsRegular)
            {
                throw new IOException("The opened copy metadata is not a regular file.");
            }

            metadataObjectId = openMetadata.ObjectId;
            var openedCheck = RepositoryPathSafety.CheckSaveTarget(copy.MetadataPath);
            if (!openedCheck.IsValid || !openedCheck.Exists
                || !FileSystemIdentity.TryGetPathRegularInfo(copy.MetadataPath, out var openedPathInfo)
                || !string.Equals(openedPathInfo.ObjectId, metadataObjectId, StringComparison.Ordinal)
                || !RepositoryPathSafety.CheckExistingDirectory(copy.Folder).IsSafe
                || !FileSystemIdentity.TryGetDirectoryObjectId(copy.Folder, out var currentFolder)
                || !string.Equals(currentFolder, folderObjectId, StringComparison.Ordinal))
            {
                throw new IOException("The opened copy metadata folder changed while writing.");
            }

            if (BeforeMetadataWriteForTests is not null)
            {
                await BeforeMetadataWriteForTests(cancellationToken);
            }

            await metadataStream.WriteAsync(bytes, cancellationToken);
            await metadataStream.FlushAsync(cancellationToken);
            metadataIdentity = await FileContentIdentity.FromOpenStreamAsync(metadataStream, cancellationToken);
            if (metadataIdentity.ObjectId is null
                || !string.Equals(metadataIdentity.ObjectId, metadataObjectId, StringComparison.Ordinal))
            {
                throw new IOException("Could not identify the opened copy metadata.");
            }

            await metadataStream.DisposeAsync();
            metadataStream = null;

            if (AfterMetadataWriteForTests is not null)
            {
                await AfterMetadataWriteForTests(copy, cancellationToken);
            }

            if (!await VerifyOwnedMetadataAsync(
                    copy.Folder, copy.MetadataPath, folderObjectId, metadataObjectId, metadataIdentity))
            {
                throw new IOException("The opened copy metadata changed before it was recorded.");
            }

            UpdateIndex(index =>
            {
                index[folderGuid] = new IndexRecord(
                    folderGuid, token, copy.Payload.ObjectId!, metadataObjectId, metadataIdentity.Sha256);
            });
            return copy with { Metadata = metadataIdentity, Token = token };
        }
        catch
        {
            if (metadataStream is not null)
            {
                await metadataStream.DisposeAsync();
                metadataStream = null;
            }

            if (metadataObjectId is not null
                && await VerifyOwnedMetadataAsync(
                    copy.Folder, copy.MetadataPath, folderObjectId, metadataObjectId, metadataIdentity))
            {
                try
                {
                    // Recheck the directory and metadata object synchronously immediately before deleting.
                    if (RepositoryPathSafety.CheckExistingDirectory(copy.Folder).IsSafe
                        && FileSystemIdentity.TryGetDirectoryObjectId(copy.Folder, out var finalFolder)
                        && string.Equals(finalFolder, folderObjectId, StringComparison.Ordinal)
                        && FileSystemIdentity.TryGetPathRegularInfo(copy.MetadataPath, out var finalInfo)
                        && string.Equals(finalInfo.ObjectId, metadataObjectId, StringComparison.Ordinal))
                    {
                        File.Delete(copy.MetadataPath);
                    }
                }
                catch (Exception exception) when (IsFileError(exception))
                {
                }
            }

            throw;
        }
    }

    private async Task<bool> VerifyOwnedMetadataAsync(
        string folder,
        string metadataPath,
        string folderObjectId,
        string metadataObjectId,
        FileContentIdentity? metadata)
    {
        try
        {
            if (!RepositoryPathSafety.CheckExistingDirectory(folder).IsSafe
                || !FileSystemIdentity.TryGetDirectoryObjectId(folder, out var currentFolder)
                || !string.Equals(currentFolder, folderObjectId, StringComparison.Ordinal))
            {
                return false;
            }

            var check = RepositoryPathSafety.CheckSaveTarget(metadataPath);
            if (!check.IsValid || !check.Exists
                || !FileSystemIdentity.TryGetPathRegularInfo(metadataPath, out var info)
                || !string.Equals(info.ObjectId, metadataObjectId, StringComparison.Ordinal))
            {
                return false;
            }

            if (metadata is not null)
            {
                var current = await FileContentIdentity.ReadAsync(metadataPath, CancellationToken.None);
                if (!FileContentIdentity.Matches(metadata, current)
                    || !string.Equals(current.ObjectId, metadataObjectId, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return RepositoryPathSafety.CheckExistingDirectory(folder).IsSafe
                && FileSystemIdentity.TryGetDirectoryObjectId(folder, out var finalFolder)
                && string.Equals(finalFolder, folderObjectId, StringComparison.Ordinal)
                && FileSystemIdentity.TryGetPathRegularInfo(metadataPath, out var finalInfo)
                && string.Equals(finalInfo.ObjectId, metadataObjectId, StringComparison.Ordinal);
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return false;
        }
    }

    /// <summary>
    /// Removes only the payload and metadata files of one failed or cancelled copy after proving each is still
    /// the object this operation created. Extra, unrelated files and folders are never deleted.
    /// </summary>
    public async Task RemoveCreatedFilesAsync(OpenedCopyFile copy)
    {
        try
        {
            if (!TryGetOwnedFolderGuid(copy.Folder, out var folderGuid)
                || !RepositoryPathSafety.CheckExistingDirectory(copy.Folder).IsSafe)
            {
                return;
            }

            var payloadDirectory = Path.Combine(copy.Folder, PayloadFolderName);
            if (_pathComparer.Equals(Path.GetDirectoryName(copy.PayloadPath), payloadDirectory)
                && await FileMatchesAsync(copy.PayloadPath, copy.Payload, CancellationToken.None))
            {
                TryDeleteFile(copy.PayloadPath);
            }

            if (copy.Metadata is not null
                && _pathComparer.Equals(copy.MetadataPath, Path.Combine(copy.Folder, MetadataName))
                && await FileMatchesAsync(copy.MetadataPath, copy.Metadata, CancellationToken.None))
            {
                TryDeleteFile(copy.MetadataPath);
            }

            RemoveIndexEntries(new HashSet<string>(StringComparer.Ordinal) { folderGuid });
            TryDeleteDirectoryIfEmpty(payloadDirectory);
            TryDeleteDirectoryIfEmpty(copy.Folder);
        }
        catch (Exception exception) when (IsFileError(exception))
        {
        }
    }

    /// <summary>Removes a payload that failed before metadata or a full identity was recorded.</summary>
    public void RemoveCreatedPayloadByObjectId(string folder, string payloadPath, string objectId)
    {
        try
        {
            if (!TryGetOwnedFolderGuid(folder, out _)
                || !RepositoryPathSafety.CheckExistingDirectory(folder).IsSafe
                || !_pathComparer.Equals(Path.GetDirectoryName(payloadPath), Path.Combine(folder, PayloadFolderName)))
            {
                return;
            }

            var check = RepositoryPathSafety.CheckSaveTarget(payloadPath);
            if (check.IsValid && check.Exists
                && FileSystemIdentity.TryGetPathRegularInfo(payloadPath, out var info)
                && string.Equals(info.ObjectId, objectId, StringComparison.Ordinal))
            {
                TryDeleteFile(payloadPath);
            }

            TryDeleteDirectoryIfEmpty(Path.Combine(folder, PayloadFolderName));
            TryDeleteDirectoryIfEmpty(folder);
        }
        catch (Exception exception) when (IsFileError(exception))
        {
        }
    }

    /// <summary>Removes only empty payload and copy folders after a failed copy, never files.</summary>
    public void RemoveEmptyCreatedFolders(string folder)
    {
        try
        {
            if (!TryGetOwnedFolderGuid(folder, out _)
                || !RepositoryPathSafety.CheckExistingDirectory(folder).IsSafe)
            {
                return;
            }

            TryDeleteDirectoryIfEmpty(Path.Combine(folder, PayloadFolderName));
            TryDeleteDirectoryIfEmpty(folder);
        }
        catch (Exception exception) when (IsFileError(exception))
        {
        }
    }

    /// <summary>Sync check immediately before launching the shell: path, layout and payload object identity.</summary>
    public bool IsPayloadUnchangedForLaunch(OpenedCopyFile copy)
    {
        if (!TryGetOwnedFolderGuid(copy.Folder, out _)
            || !RepositoryPathSafety.CheckExistingDirectory(copy.Folder).IsSafe
            || !_pathComparer.Equals(Path.GetDirectoryName(copy.PayloadPath), Path.Combine(copy.Folder, PayloadFolderName))
            || copy.Payload.ObjectId is null)
        {
            return false;
        }

        var check = RepositoryPathSafety.CheckSaveTarget(copy.PayloadPath);
        return check.IsValid && check.Exists
            && FileSystemIdentity.TryGetPathRegularInfo(copy.PayloadPath, out var info)
            && string.Equals(info.ObjectId, copy.Payload.ObjectId, StringComparison.Ordinal)
            && info.Length == copy.Payload.Length
            && info.LastWriteUtc == copy.Payload.LastWriteTimeUtc
            && info.CreationUtc == copy.Payload.CreationTimeUtc;
    }

    /// <summary>
    /// Deletes unchanged owned copies older than the age limit, then trims the oldest owned copies over the count
    /// or size limit. Protected copies are skipped and do not count toward the quota. Individual errors are ignored.
    /// </summary>
    public int Cleanup(DateTimeOffset now)
    {
        if (!Directory.Exists(OpenedRoot) || !RepositoryPathSafety.CheckExistingDirectory(OpenedRoot).IsSafe)
        {
            return 0;
        }

        PruneExpiredLaunches(now);
        string[] directories;
        try
        {
            directories = Directory.GetDirectories(OpenedRoot);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return 0;
        }

        var index = ReadIndex();
        var owned = new List<OwnedCopy>();
        foreach (var folder in directories)
        {
            try
            {
                if (TryReadOwned(folder, now, index) is { } copy)
                {
                    owned.Add(copy);
                }
            }
            catch (Exception exception) when (IsFileError(exception))
            {
            }
        }

        var deleted = 0;
        var deletedGuids = new HashSet<string>(StringComparer.Ordinal);
        var nowUtc = now.UtcDateTime;
        foreach (var copy in owned.OrderBy(item => item.Payload.LastWriteTimeUtc).ToArray())
        {
            if (nowUtc - copy.Payload.LastWriteTimeUtc > _maxAge && DeleteOwned(copy, now, index))
            {
                owned.Remove(copy);
                deletedGuids.Add(copy.Guid);
                deleted++;
            }
        }

        var totalBytes = owned.Sum(item => item.Payload.Length);
        foreach (var copy in owned.OrderBy(item => item.Payload.LastWriteTimeUtc).ToArray())
        {
            if (owned.Count <= _maxCopies && totalBytes <= _maxBytes)
            {
                break;
            }

            if (DeleteOwned(copy, now, index))
            {
                owned.Remove(copy);
                deletedGuids.Add(copy.Guid);
                totalBytes -= copy.Payload.Length;
                deleted++;
            }
        }

        if (deletedGuids.Count > 0)
        {
            RemoveIndexEntries(deletedGuids);
        }

        return deleted;
    }

    /// <summary>Runs <see cref="Cleanup"/> on a worker thread so opening a file never waits for the cache scan.</summary>
    public void ScheduleCleanup(DateTimeOffset now, Action<Exception>? onError = null)
    {
        _ = Task.Run(() =>
        {
            try
            {
                Cleanup(now);
            }
            catch (Exception exception)
            {
                onError?.Invoke(exception);
            }
        });
    }

    private string EnsureOpenedRoot()
    {
        string cacheFull;
        try
        {
            cacheFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_cacheDirectory));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new IOException("The cache folder path is not valid.", exception);
        }

        var probe = cacheFull;
        while (probe.Length > 0 && !Directory.Exists(probe))
        {
            if (File.Exists(probe))
            {
                throw new IOException("The cache folder is not a directory.");
            }

            var parent = Path.GetDirectoryName(probe);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, probe, PathComparison))
            {
                throw new IOException("The cache folder is not available.");
            }

            probe = Path.TrimEndingDirectorySeparator(parent);
        }

        var ancestorCheck = RepositoryPathSafety.CheckExistingDirectory(probe);
        if (!ancestorCheck.IsSafe)
        {
            throw new IOException(ancestorCheck.Reason ?? "The cache folder is not available.");
        }

        Directory.CreateDirectory(OpenedRoot);
        var rootCheck = RepositoryPathSafety.CheckExistingDirectory(OpenedRoot);
        if (!rootCheck.IsSafe)
        {
            throw new IOException(rootCheck.Reason ?? "The opened copies folder is not available.");
        }

        return OpenedRoot;
    }

    private void PruneExpiredLaunches(DateTimeOffset now)
    {
        lock (_gate)
        {
            foreach (var folder in _launched
                         .Where(pair => now - pair.Value >= _launchGrace)
                         .Select(pair => pair.Key)
                         .ToArray())
            {
                _launched.Remove(folder);
            }
        }
    }

    private bool IsProtected(string folder, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_pending.Contains(folder))
            {
                return true;
            }

            return _launched.TryGetValue(folder, out var launched) && now - launched < _launchGrace;
        }
    }

    private OwnedCopy? TryReadOwned(string folder, DateTimeOffset now, IReadOnlyDictionary<string, IndexRecord> index)
    {
        folder = NormalizePath(folder);
        if (!TryGetOwnedFolderGuid(folder, out var guid)
            || IsProtected(folder, now)
            || !index.TryGetValue(guid, out var record)
            || !RepositoryPathSafety.CheckExistingDirectory(folder).IsSafe)
        {
            return null;
        }

        var metadataPath = Path.Combine(folder, MetadataName);
        var payloadDirectory = Path.Combine(folder, PayloadFolderName);
        var entries = Directory.GetFileSystemEntries(folder);
        if (entries.Length != 2
            || !entries.Any(entry => _pathComparer.Equals(entry, metadataPath))
            || !entries.Any(entry => _pathComparer.Equals(entry, payloadDirectory))
            || !RepositoryPathSafety.CheckExistingDirectory(payloadDirectory).IsSafe
            || !FileSystemIdentity.TryGetPathRegularInfo(metadataPath, out _))
        {
            return null;
        }

        var payloadEntries = Directory.GetFileSystemEntries(payloadDirectory);
        if (payloadEntries.Length != 1)
        {
            return null;
        }

        var payloadPath = payloadEntries[0];
        if (!FileSystemIdentity.TryGetPathRegularInfo(payloadPath, out _))
        {
            return null;
        }

        FileContentIdentity metadataState;
        FileContentIdentity payloadState;
        try
        {
            metadataState = FileContentIdentity.ReadAsync(metadataPath, CancellationToken.None).GetAwaiter().GetResult();
            payloadState = FileContentIdentity.ReadAsync(payloadPath, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception exception) when (IsFileError(exception) || exception is IOException or OperationCanceledException)
        {
            return null;
        }

        if (metadataState.ObjectId is null || payloadState.ObjectId is null
            || !string.Equals(metadataState.ObjectId, record.MetadataObjectId, StringComparison.Ordinal)
            || !string.Equals(metadataState.Sha256, record.MetadataSha256, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(payloadState.ObjectId, record.PayloadObjectId, StringComparison.Ordinal))
        {
            return null;
        }

        var metadata = ReadMetadata(metadataPath);
        if (metadata is null
            || !string.Equals(metadata.Folder, guid, StringComparison.Ordinal)
            || !string.Equals(metadata.Token, record.Token, StringComparison.Ordinal)
            || !_pathComparer.Equals(Path.GetDirectoryName(payloadPath), payloadDirectory)
            || !string.Equals(Path.GetFileName(payloadPath), metadata.Name, StringComparison.Ordinal))
        {
            return null;
        }

        var expectedPayload = new FileContentIdentity(
            metadata.Length,
            new DateTime(metadata.LastWriteUtcTicks, DateTimeKind.Utc),
            new DateTime(metadata.CreationUtcTicks, DateTimeKind.Utc),
            metadata.Sha256,
            record.PayloadObjectId);
        if (!FileContentIdentity.Matches(payloadState, expectedPayload))
        {
            return null;
        }

        return new OwnedCopy(guid, folder, payloadPath, metadataPath, payloadDirectory, payloadState, metadataState);
    }

    private bool DeleteOwned(OwnedCopy copy, DateTimeOffset now, IReadOnlyDictionary<string, IndexRecord> index)
    {
        try
        {
            var current = TryReadOwned(copy.Folder, now, index);
            if (current is null
                || !_pathComparer.Equals(current.PayloadPath, copy.PayloadPath)
                || !_pathComparer.Equals(current.MetadataPath, copy.MetadataPath)
                || !FileContentIdentity.Matches(current.Payload, copy.Payload)
                || current.Metadata is null || copy.Metadata is null
                || !FileContentIdentity.Matches(current.Metadata, copy.Metadata))
            {
                return false;
            }

            // Verify both object ids right before deleting either file.
            if (!FileSystemIdentity.TryGetPathRegularInfo(current.PayloadPath, out var payloadInfo)
                || !string.Equals(payloadInfo.ObjectId, current.Payload.ObjectId, StringComparison.Ordinal)
                || !FileSystemIdentity.TryGetPathRegularInfo(current.MetadataPath, out var metadataInfo)
                || !string.Equals(metadataInfo.ObjectId, current.Metadata.ObjectId, StringComparison.Ordinal))
            {
                return false;
            }

            File.Delete(current.PayloadPath);

            var metadataAfter = FileContentIdentity.ReadAsync(current.MetadataPath, CancellationToken.None)
                .GetAwaiter().GetResult();
            if (!FileContentIdentity.Matches(metadataAfter, current.Metadata))
            {
                return true;
            }

            File.Delete(current.MetadataPath);
            TryDeleteDirectoryIfEmpty(current.PayloadDirectory);
            TryDeleteDirectoryIfEmpty(current.Folder);
            return true;
        }
        catch (Exception exception) when (IsFileError(exception) || exception is IOException or OperationCanceledException)
        {
            return false;
        }
    }

    private Dictionary<string, IndexRecord> ReadIndex()
    {
        var result = new Dictionary<string, IndexRecord>(StringComparer.Ordinal);
        var indexPath = Path.Combine(OpenedRoot, IndexName);
        if (!RepositoryPathSafety.CheckExistingDirectory(OpenedRoot).IsSafe)
        {
            return result;
        }

        try
        {
            using var stream = FileSystemIdentity.OpenRegularFileRead(indexPath);
            if (stream is null)
            {
                return result;
            }

            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
            var first = true;
            while (reader.ReadLine() is { } line)
            {
                if (first)
                {
                    first = false;
                    if (line != "version=1")
                    {
                        return new Dictionary<string, IndexRecord>(StringComparer.Ordinal);
                    }

                    continue;
                }

                var parts = line.Split('|');
                if (parts.Length != 5 || !IsGuidText(parts[0]))
                {
                    continue;
                }

                result[parts[0]] = new IndexRecord(parts[0], parts[1], parts[2], parts[3], parts[4]);
            }
        }
        catch (Exception exception) when (IsFileError(exception) || exception is DecoderFallbackException)
        {
            return new Dictionary<string, IndexRecord>(StringComparer.Ordinal);
        }

        return result;
    }

    private void UpdateIndex(Action<Dictionary<string, IndexRecord>> change)
    {
        lock (_gate)
        {
            if (!Directory.Exists(OpenedRoot) || !RepositoryPathSafety.CheckExistingDirectory(OpenedRoot).IsSafe)
            {
                throw new IOException("The opened copies folder is not available.");
            }

            var index = ReadIndex();
            change(index);
            WriteIndex(index);
        }
    }

    private void RemoveIndexEntries(HashSet<string> guids)
    {
        try
        {
            lock (_gate)
            {
                var index = ReadIndex();
                if (!guids.Any(index.ContainsKey))
                {
                    return;
                }

                foreach (var guid in guids)
                {
                    index.Remove(guid);
                }

                WriteIndex(index);
            }
        }
        catch (Exception exception) when (IsFileError(exception))
        {
        }
    }

    private void WriteIndex(IReadOnlyDictionary<string, IndexRecord> index)
    {
        var indexPath = Path.Combine(OpenedRoot, IndexName);
        if (RepositoryPathSafety.IsLinkOrReparse(indexPath))
        {
            throw new IOException("The opened copies index is a symbolic link.");
        }

        if (index.Count == 0)
        {
            if (File.Exists(indexPath) && !RepositoryPathSafety.IsLinkOrReparse(indexPath))
            {
                File.Delete(indexPath);
            }

            return;
        }

        var builder = new StringBuilder("version=1\n");
        foreach (var record in index.Values.OrderBy(item => item.Guid, StringComparer.Ordinal))
        {
            builder.Append(record.Guid)
                .Append('|').Append(record.Token)
                .Append('|').Append(record.PayloadObjectId)
                .Append('|').Append(record.MetadataObjectId)
                .Append('|').Append(record.MetadataSha256)
                .Append('\n');
        }

        var bytes = new UTF8Encoding(false).GetBytes(builder.ToString());
        var temporary = Path.Combine(OpenedRoot, $".wp-index-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush();
            }

            File.Move(temporary, indexPath, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception exception) when (IsFileError(exception))
            {
            }

            throw;
        }
    }

    private bool TryGetOwnedFolderGuid(string folder, out string guid)
    {
        guid = string.Empty;
        try
        {
            if (!IsDirectChildOfOpenedRoot(folder))
            {
                return false;
            }

            var name = Path.GetFileName(NormalizePath(folder));
            if (!IsGuidText(name))
            {
                return false;
            }

            guid = name;
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static bool IsGuidText(string value) =>
        value.Length == 32
        && Guid.TryParseExact(value, "N", out var parsed)
        && string.Equals(parsed.ToString("N"), value, StringComparison.Ordinal);

    private static Metadata? ReadMetadata(string metadataPath)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var stream = FileSystemIdentity.OpenRegularFileRead(metadataPath);
            if (stream is null)
            {
                return null;
            }

            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
            while (reader.ReadLine() is { } line)
            {
                var equals = line.IndexOf('=');
                if (equals > 0)
                {
                    values[line[..equals]] = line[(equals + 1)..];
                }
            }
        }
        catch (Exception exception) when (IsFileError(exception) || exception is DecoderFallbackException)
        {
            return null;
        }

        if (!values.TryGetValue("version", out var version) || version != "3"
            || !values.TryGetValue("folder", out var folder)
            || !values.TryGetValue("token", out var token)
            || !values.TryGetValue("name", out var encoded)
            || !values.TryGetValue("length", out var lengthText)
            || !values.TryGetValue("lastWriteUtcTicks", out var lastWriteText)
            || !values.TryGetValue("creationUtcTicks", out var creationText)
            || !values.TryGetValue("sha256", out var sha256)
            || !long.TryParse(lengthText, out var length) || length < 0
            || !long.TryParse(lastWriteText, out var lastWrite)
            || !long.TryParse(creationText, out var creation)
            || sha256.Length != 64 || !sha256.All(Uri.IsHexDigit)
            || !IsGuidText(folder) || token.Length == 0)
        {
            return null;
        }

        try
        {
            var name = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            if (name.Length == 0 || name is "." or ".." || name.Contains('/') || name.Contains('\\'))
            {
                return null;
            }

            return new Metadata(folder, token, name, length, lastWrite, creation, sha256);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private async Task<bool> FileMatchesAsync(string path, FileContentIdentity expected, CancellationToken cancellationToken)
    {
        try
        {
            var check = RepositoryPathSafety.CheckSaveTarget(path);
            if (!check.IsValid || !check.Exists || check.Identity is null)
            {
                return false;
            }

            var current = await FileContentIdentity.ReadAsync(path, cancellationToken);
            if (!FileContentIdentity.Matches(current, expected))
            {
                return false;
            }

            var after = RepositoryPathSafety.CheckSaveTarget(path);
            return after.IsValid && after.Exists && after.Identity is not null
                && FileSystemIdentity.TryGetPathRegularInfo(path, out var info)
                && expected.ObjectId is not null
                && string.Equals(info.ObjectId, expected.ObjectId, StringComparison.Ordinal);
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return false;
        }
    }

    private bool IsDirectChildOfOpenedRoot(string folder)
    {
        try
        {
            var root = NormalizePath(OpenedRoot);
            var full = NormalizePath(folder);
            return _pathComparer.Equals(Path.GetDirectoryName(full), root);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static string NormalizePath(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (!RepositoryPathSafety.IsLinkOrReparse(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (IsFileError(exception))
        {
        }
    }

    private static void TryDeleteDirectoryIfEmpty(string path)
    {
        try
        {
            if (RepositoryPathSafety.CheckExistingDirectory(path).IsSafe
                && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path);
            }
        }
        catch (Exception exception) when (IsFileError(exception))
        {
        }
    }

    private static bool IsFileError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or System.Security.SecurityException;

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private sealed record Metadata(
        string Folder,
        string Token,
        string Name,
        long Length,
        long LastWriteUtcTicks,
        long CreationUtcTicks,
        string Sha256);

    private sealed record IndexRecord(
        string Guid,
        string Token,
        string PayloadObjectId,
        string MetadataObjectId,
        string MetadataSha256);

    private sealed record OwnedCopy(
        string Guid,
        string Folder,
        string PayloadPath,
        string MetadataPath,
        string PayloadDirectory,
        FileContentIdentity Payload,
        FileContentIdentity Metadata);
}
