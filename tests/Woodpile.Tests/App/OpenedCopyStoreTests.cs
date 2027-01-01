using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class OpenedCopyStoreTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
    private readonly string _cache = Directory.CreateTempSubdirectory("woodpile-copies-").FullName;

    public void Dispose() => TestDirectory.Delete(_cache);

    [Fact]
    public void AppPaths_ForCacheDirectory_UsesTheGivenRoot()
    {
        var paths = AppPaths.ForCacheDirectory(Path.Combine(_cache, "custom"));

        Assert.Equal(Path.Combine(_cache, "custom"), paths.CacheDirectory);
        var store = new OpenedCopyStore(paths);
        Assert.Equal(Path.Combine(_cache, "custom", "opened"), store.OpenedRoot);
    }

    [Fact]
    public void Defaults_MatchTheAgreedLimits()
    {
        Assert.Equal(20, OpenedCopyStore.DefaultMaxCopies);
        Assert.Equal(200L * 1024 * 1024, OpenedCopyStore.DefaultMaxBytes);
        Assert.Equal(TimeSpan.FromDays(7), OpenedCopyStore.DefaultMaxAge);
        Assert.Equal(TimeSpan.FromMinutes(10), OpenedCopyStore.DefaultLaunchGrace);
    }

    [Fact]
    public async Task CreateCopyFolder_PutsMetadataOutsideThePayload()
    {
        var store = CreateStore();
        var first = store.CreateCopyFolder();
        var second = store.CreateCopyFolder();

        Assert.NotEqual(first, second);
        Assert.Equal(store.OpenedRoot, Path.GetDirectoryName(first));
        var payload = (await WriteCopyAsync(store, first, OpenedCopyStore.MetadataName, "payload", Now)).PayloadPath;

        Assert.True(File.Exists(payload));
        Assert.Equal("payload", await File.ReadAllTextAsync(payload, TestContext.Current.CancellationToken));
        Assert.Equal(OpenedCopyStore.MetadataName, Path.GetFileName(payload));
        Assert.Equal(OpenedCopyStore.PayloadFolderName, Path.GetFileName(Path.GetDirectoryName(payload)));
        Assert.True(File.Exists(Path.Combine(first, OpenedCopyStore.MetadataName)));
        Assert.NotEqual(payload, Path.Combine(first, OpenedCopyStore.MetadataName));
    }

    [Fact]
    public async Task Cleanup_DeletesOldUnchangedCopiesAndKeepsRecentAndModifiedOnes()
    {
        var store = CreateStore();
        var old = store.CreateCopyFolder();
        await WriteCopyAsync(store, old, "old.txt", "old", Now - TimeSpan.FromDays(8));
        var recent = store.CreateCopyFolder();
        await WriteCopyAsync(store, recent, "recent.txt", "recent", Now - TimeSpan.FromDays(2));
        var modifiedContent = store.CreateCopyFolder();
        var modifiedCopy = (await WriteCopyAsync(store, modifiedContent, "changed.txt", "abc", Now - TimeSpan.FromDays(9))).PayloadPath;
        File.WriteAllText(modifiedCopy, "abc changed");
        var modifiedTime = store.CreateCopyFolder();
        var touchedCopy = (await WriteCopyAsync(store, modifiedTime, "touched.txt", "same", Now - TimeSpan.FromDays(9))).PayloadPath;
        File.SetLastWriteTimeUtc(touchedCopy, (Now - TimeSpan.FromDays(1)).UtcDateTime);

        var deleted = store.Cleanup(Now);

        Assert.Equal(1, deleted);
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(recent));
        Assert.True(Directory.Exists(modifiedContent));
        Assert.True(Directory.Exists(modifiedTime));
    }

    [Fact]
    public async Task Cleanup_KeepsAFolderWhenThePayloadContentChangedWithTheSameSizeAndTime()
    {
        var store = CreateStore();
        var folder = store.CreateCopyFolder();
        var written = await WriteCopyAsync(store, folder, "same.txt", "abcd", Now - TimeSpan.FromDays(9));
        File.WriteAllText(written.PayloadPath, "wxyz");
        File.SetLastWriteTimeUtc(written.PayloadPath, written.Payload.LastWriteTimeUtc);

        var deleted = store.Cleanup(Now);

        Assert.Equal(0, deleted);
        Assert.True(File.Exists(written.PayloadPath));
    }

    [Fact]
    public async Task Cleanup_KeepsForeignFoldersAndFoldersWithExtraEntries()
    {
        var store = CreateStore();
        var foreignFolder = Path.Combine(store.OpenedRoot, "foreign");
        Directory.CreateDirectory(foreignFolder);
        File.WriteAllText(Path.Combine(foreignFolder, "keep.txt"), "keep");
        var extraFolder = store.CreateCopyFolder();
        var copy = await WriteCopyAsync(store, extraFolder, "a.txt", "a", Now - TimeSpan.FromDays(10));
        File.WriteAllText(Path.Combine(extraFolder, "user-note.txt"), "mine");
        var extraInPayload = store.CreateCopyFolder();
        var payloadCopy = await WriteCopyAsync(store, extraInPayload, "b.txt", "b", Now - TimeSpan.FromDays(10));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(payloadCopy.PayloadPath)!, "other.txt"), "other");
        var noMetadata = store.CreateCopyFolder();
        Directory.CreateDirectory(Path.Combine(noMetadata, OpenedCopyStore.PayloadFolderName));
        File.WriteAllText(Path.Combine(noMetadata, OpenedCopyStore.PayloadFolderName, "a.txt"), "a");

        var deleted = store.Cleanup(Now);

        Assert.Equal(0, deleted);
        Assert.True(File.Exists(Path.Combine(foreignFolder, "keep.txt")));
        Assert.True(File.Exists(copy.PayloadPath));
        Assert.True(File.Exists(Path.Combine(extraFolder, "user-note.txt")));
        Assert.True(File.Exists(payloadCopy.PayloadPath));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(payloadCopy.PayloadPath)!, "other.txt")));
        Assert.True(Directory.Exists(noMetadata));
    }

    [Fact]
    public async Task Cleanup_TrimsTheOldestUnchangedCopiesOverTheCountLimit()
    {
        var store = new OpenedCopyStore(_cache, maxCopies: 2, maxBytes: 1000, maxAge: TimeSpan.FromDays(7));
        var oldest = store.CreateCopyFolder();
        await WriteCopyAsync(store, oldest, "1.txt", "1111", Now - TimeSpan.FromMinutes(3));
        var middle = store.CreateCopyFolder();
        await WriteCopyAsync(store, middle, "2.txt", "2222", Now - TimeSpan.FromMinutes(2));
        var newest = store.CreateCopyFolder();
        await WriteCopyAsync(store, newest, "3.txt", "3333", Now - TimeSpan.FromMinutes(1));

        var deleted = store.Cleanup(Now);

        Assert.Equal(1, deleted);
        Assert.False(Directory.Exists(oldest));
        Assert.True(Directory.Exists(middle));
        Assert.True(Directory.Exists(newest));
    }

    [Fact]
    public async Task Cleanup_TrimsTheOldestUnchangedCopiesOverTheByteLimit()
    {
        var store = new OpenedCopyStore(_cache, maxCopies: 10, maxBytes: 8, maxAge: TimeSpan.FromDays(7));
        var oldest = store.CreateCopyFolder();
        await WriteCopyAsync(store, oldest, "1.txt", "1111", Now - TimeSpan.FromMinutes(3));
        var middle = store.CreateCopyFolder();
        await WriteCopyAsync(store, middle, "2.txt", "2222", Now - TimeSpan.FromMinutes(2));
        var newest = store.CreateCopyFolder();
        await WriteCopyAsync(store, newest, "3.txt", "3333", Now - TimeSpan.FromMinutes(1));

        var deleted = store.Cleanup(Now);

        Assert.Equal(1, deleted);
        Assert.False(Directory.Exists(oldest));
        Assert.True(Directory.Exists(middle));
        Assert.True(Directory.Exists(newest));
    }

    [Fact]
    public async Task Cleanup_ModifiedCopiesAreNeverDeletedForQuota()
    {
        var store = new OpenedCopyStore(_cache, maxCopies: 1, maxBytes: 1000, maxAge: TimeSpan.FromDays(7));
        var modified = store.CreateCopyFolder();
        var modifiedCopy = (await WriteCopyAsync(store, modified, "modified.txt", "abc", Now - TimeSpan.FromMinutes(3))).PayloadPath;
        File.WriteAllText(modifiedCopy, "different");
        var older = store.CreateCopyFolder();
        await WriteCopyAsync(store, older, "older.txt", "old", Now - TimeSpan.FromMinutes(2));
        var newest = store.CreateCopyFolder();
        await WriteCopyAsync(store, newest, "newest.txt", "new", Now - TimeSpan.FromMinutes(1));

        var deleted = store.Cleanup(Now);

        Assert.Equal(1, deleted);
        Assert.True(Directory.Exists(modified));
        Assert.False(Directory.Exists(older));
        Assert.True(Directory.Exists(newest));
    }

    [Fact]
    public async Task Cleanup_PendingAndLaunchedCopiesAreProtectedAndQuotaDefers()
    {
        var now = Now;
        var store = new OpenedCopyStore(
            _cache, maxCopies: 20, maxBytes: 4, maxAge: TimeSpan.FromDays(7), clock: () => now, launchGrace: TimeSpan.FromMinutes(10));
        var pendingFolder = store.CreateCopyFolder();
        await WriteCopyAsync(store, pendingFolder, "pending.txt", "1234567890", now - TimeSpan.FromDays(9));
        var lease = store.TrackPending(pendingFolder);

        Assert.Equal(0, store.Cleanup(now));
        Assert.True(Directory.Exists(pendingFolder));

        var launchedFolder = store.CreateCopyFolder();
        await WriteCopyAsync(store, launchedFolder, "launched.txt", "1234567890", now - TimeSpan.FromDays(9));
        var launchedLease = store.TrackPending(launchedFolder);
        launchedLease.MarkLaunched();
        launchedLease.Dispose();

        Assert.Equal(0, store.Cleanup(now));
        Assert.True(Directory.Exists(pendingFolder));
        Assert.True(Directory.Exists(launchedFolder));

        now += TimeSpan.FromMinutes(5);
        Assert.Equal(0, store.Cleanup(now));
        Assert.True(Directory.Exists(launchedFolder));

        now += TimeSpan.FromMinutes(6);
        Assert.Equal(1, store.Cleanup(now));
        Assert.False(Directory.Exists(launchedFolder));
        Assert.True(Directory.Exists(pendingFolder));

        lease.Dispose();
        Assert.Equal(1, store.Cleanup(now));
        Assert.False(Directory.Exists(pendingFolder));
    }

    [Fact]
    public async Task Cleanup_EmptyQuotaStillCannotTrimWhenAllCopiesAreProtected()
    {
        var now = Now;
        var store = new OpenedCopyStore(
            _cache, maxCopies: 0, maxBytes: 0, maxAge: TimeSpan.FromDays(7), clock: () => now, launchGrace: TimeSpan.FromMinutes(10));
        var folder = store.CreateCopyFolder();
        await WriteCopyAsync(store, folder, "a.txt", "data", now);
        var lease = store.TrackPending(folder);
        lease.MarkLaunched();
        lease.Dispose();

        Assert.Equal(0, store.Cleanup(now));
        Assert.True(Directory.Exists(folder));

        now += TimeSpan.FromMinutes(11);
        Assert.Equal(1, store.Cleanup(now));
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task Cleanup_IgnoresGuidFolderWithCopiedMetadataThatIsNotInTheOwnershipIndex()
    {
        var store = CreateStore();
        var owned = store.CreateCopyFolder();
        var written = await WriteCopyAsync(store, owned, "a.txt", "data", Now - TimeSpan.FromMinutes(1));
        var foreignGuid = Guid.NewGuid().ToString("N");
        var foreign = Path.Combine(store.OpenedRoot, foreignGuid);
        Directory.CreateDirectory(Path.Combine(foreign, OpenedCopyStore.PayloadFolderName));
        File.Copy(written.PayloadPath, Path.Combine(foreign, OpenedCopyStore.PayloadFolderName, "a.txt"));
        var metadataText = await File.ReadAllTextAsync(written.MetadataPath, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(foreign, OpenedCopyStore.MetadataName), metadataText.Replace(owned.Split(Path.DirectorySeparatorChar)[^1], foreignGuid, StringComparison.Ordinal), TestContext.Current.CancellationToken);

        var deleted = store.Cleanup(Now);

        Assert.Equal(0, deleted);
        Assert.True(Directory.Exists(foreign));
        Assert.True(File.Exists(Path.Combine(foreign, OpenedCopyStore.PayloadFolderName, "a.txt")));
        Assert.True(File.Exists(Path.Combine(foreign, OpenedCopyStore.MetadataName)));
    }

    [Fact]
    public async Task Cleanup_IgnoresNonGuidFolderWithMatchingMetadataAndPayload()
    {
        var store = CreateStore();
        var owned = store.CreateCopyFolder();
        var written = await WriteCopyAsync(store, owned, "a.txt", "data", Now - TimeSpan.FromDays(30));
        var foreign = Path.Combine(store.OpenedRoot, "not-a-guid");
        Directory.CreateDirectory(Path.Combine(foreign, OpenedCopyStore.PayloadFolderName));
        File.Copy(written.PayloadPath, Path.Combine(foreign, OpenedCopyStore.PayloadFolderName, "a.txt"));
        File.Copy(written.MetadataPath, Path.Combine(foreign, OpenedCopyStore.MetadataName));

        _ = store.Cleanup(Now);

        Assert.True(Directory.Exists(foreign));
        Assert.True(File.Exists(Path.Combine(foreign, OpenedCopyStore.PayloadFolderName, "a.txt")));
        Assert.True(File.Exists(Path.Combine(foreign, OpenedCopyStore.MetadataName)));
    }

    [Fact]
    public async Task Cleanup_DoesNotDeleteWhenSidecarOrPayloadWasReplaced()
    {
        var store = CreateStore();
        var sidecarFolder = store.CreateCopyFolder();
        var sidecarCopy = await WriteCopyAsync(store, sidecarFolder, "a.txt", "data", Now - TimeSpan.FromDays(30));
        await File.WriteAllTextAsync(sidecarCopy.MetadataPath, (await File.ReadAllTextAsync(sidecarCopy.MetadataPath, TestContext.Current.CancellationToken)).Replace("token=", "token=changed", StringComparison.Ordinal), TestContext.Current.CancellationToken);
        var payloadFolder = store.CreateCopyFolder();
        var payloadCopy = await WriteCopyAsync(store, payloadFolder, "b.txt", "data", Now - TimeSpan.FromDays(30));
        File.Delete(payloadCopy.PayloadPath);
        File.WriteAllText(payloadCopy.PayloadPath, "data");

        var deleted = store.Cleanup(Now);

        Assert.Equal(0, deleted);
        Assert.True(Directory.Exists(sidecarFolder));
        Assert.True(File.Exists(sidecarCopy.PayloadPath));
        Assert.True(File.Exists(sidecarCopy.MetadataPath));
        Assert.True(Directory.Exists(payloadFolder));
        Assert.True(File.Exists(payloadCopy.PayloadPath));
        Assert.True(File.Exists(payloadCopy.MetadataPath));
    }

    [Fact]
    public async Task WriteMetadata_FailureAfterSidecarReplacement_LeavesForeignFile()
    {
        var store = CreateStore();
        var folder = store.CreateCopyFolder();
        var payloadDirectory = store.CreatePayloadDirectory(folder);
        var payloadPath = Path.Combine(payloadDirectory, "a.txt");
        File.WriteAllText(payloadPath, "data");
        var copy = await store.TrackPayloadAsync(folder, payloadPath, TestContext.Current.CancellationToken);
        store.AfterMetadataWriteForTests = (created, _) =>
        {
            File.Delete(created.MetadataPath);
            File.WriteAllText(created.MetadataPath, "foreign sidecar");
            throw new IOException("metadata write failed");
        };

        await Assert.ThrowsAsync<IOException>(() => store.WriteMetadataAsync(copy, TestContext.Current.CancellationToken));

        Assert.Equal("foreign sidecar", await File.ReadAllTextAsync(copy.MetadataPath, TestContext.Current.CancellationToken));
        Assert.Equal("data", await File.ReadAllTextAsync(copy.PayloadPath, TestContext.Current.CancellationToken));
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData(true)]
    public async Task WriteMetadata_FailureAfterAncestorSwap_LeavesForeignFile(bool _)
    {
        var store = CreateStore();
        var folder = store.CreateCopyFolder();
        var payloadDirectory = store.CreatePayloadDirectory(folder);
        var payloadPath = Path.Combine(payloadDirectory, "a.txt");
        File.WriteAllText(payloadPath, "data");
        var copy = await store.TrackPayloadAsync(folder, payloadPath);
        var outside = Path.Combine(_cache, "outside-metadata");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, OpenedCopyStore.MetadataName), "foreign in outside");
        var moved = Path.Combine(_cache, "moved-copy");
        store.AfterMetadataWriteForTests = (_, _) =>
        {
            Directory.Move(folder, moved);
            Directory.CreateSymbolicLink(folder, outside);
            throw new IOException("metadata failed after swap");
        };

        await Assert.ThrowsAsync<IOException>(() => store.WriteMetadataAsync(copy));

        Assert.Equal("foreign in outside", await File.ReadAllTextAsync(Path.Combine(outside, OpenedCopyStore.MetadataName)));
        Assert.True(File.Exists(Path.Combine(outside, OpenedCopyStore.MetadataName)));
        Assert.False(File.Exists(Path.Combine(outside, OpenedCopyStore.MetadataName + ".deleted")));
    }

    [Fact]
    public async Task WriteMetadata_FailureDuringWrite_RemovesOnlyItsOwnFile()
    {
        var store = CreateStore();
        var folder = store.CreateCopyFolder();
        var payloadDirectory = store.CreatePayloadDirectory(folder);
        var payloadPath = Path.Combine(payloadDirectory, "a.txt");
        File.WriteAllText(payloadPath, "data");
        var copy = await store.TrackPayloadAsync(folder, payloadPath, TestContext.Current.CancellationToken);
        store.BeforeMetadataWriteForTests = _ => throw new OperationCanceledException();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.WriteMetadataAsync(copy, TestContext.Current.CancellationToken));

        Assert.False(File.Exists(copy.MetadataPath));
        Assert.True(File.Exists(copy.PayloadPath));
        Assert.True(Directory.Exists(folder));
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData(true)]
    public async Task Cleanup_DoesNotFollowLinks(bool _)
    {
        var store = CreateStore();
        var outside = Directory.CreateTempSubdirectory("woodpile-outside-").FullName;
        try
        {
            var outsideCopy = Path.Combine(outside, "value.txt");
            File.WriteAllText(outsideCopy, "outside");
            File.SetLastWriteTimeUtc(outsideCopy, (Now - TimeSpan.FromDays(30)).UtcDateTime);
            var linked = store.CreateCopyFolder();
            var written = await WriteCopyAsync(store, linked, "copy.txt", "inside", Now - TimeSpan.FromDays(30));
            File.Delete(written.PayloadPath);
            File.CreateSymbolicLink(written.PayloadPath, outsideCopy);

            var deleted = store.Cleanup(Now);

            Assert.Equal(0, deleted);
            Assert.True(File.Exists(outsideCopy));
            Assert.True(Directory.Exists(linked));
        }
        finally
        {
            TestDirectory.Delete(outside);
        }
    }

    private OpenedCopyStore CreateStore() => new(AppPaths.ForCacheDirectory(_cache));

    private static async Task<OpenedCopyFile> WriteCopyAsync(
        OpenedCopyStore store,
        string folder,
        string name,
        string content,
        DateTimeOffset lastWrite)
    {
        var payloadDirectory = store.CreatePayloadDirectory(folder);
        var path = Path.Combine(payloadDirectory, name);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, lastWrite.UtcDateTime);
        var copy = await store.TrackPayloadAsync(folder, path);
        return await store.WriteMetadataAsync(copy);
    }
}
