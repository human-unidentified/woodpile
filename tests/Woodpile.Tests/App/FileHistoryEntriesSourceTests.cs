using System.Collections;
using System.Collections.Specialized;
using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class FileHistoryEntriesSourceTests
{
    [Fact]
    public void EmptySource_HasNoEntries()
    {
        var source = new FileHistoryEntriesSource();

        Assert.Empty(source);
        Assert.True(source.IsReadOnly);
        Assert.False(source.IsFixedSize);
        Assert.False(source.IsSynchronized);
        Assert.Same(source, source.SyncRoot);
        Assert.Empty(source);
        Assert.Equal(-1, source.IndexOfSha("missing"));
        Assert.Throws<ArgumentOutOfRangeException>(() => source[0]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(200)]
    [InlineData(201)]
    public async Task AddRange_AddsBatchWithOneEvent(int count)
    {
        var source = new FileHistoryEntriesSource();
        var events = new List<NotifyCollectionChangedEventArgs>();
        source.CollectionChanged += (_, e) => events.Add(e);
        var entries = CreateEntries(count);

        source.AddRange(entries);

        Assert.Equal(count, source.Count);
        Assert.Equal(entries, source.ToArray());
        for (var i = 0; i < entries.Length; i++)
        {
            Assert.Same(entries[i], source[i]);
        }

        var change = Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Add, change.Action);
        Assert.Equal(0, change.NewStartingIndex);
        Assert.Equal(entries, change.NewItems!.Cast<FileHistoryEntry>().ToArray());
    }

    [Fact]
    public void AddRange_AppendsAfterExistingEntries_AndEmptyBatchRaisesNoEvent()
    {
        var source = new FileHistoryEntriesSource();
        var first = CreateEntries(3, "first");
        var second = CreateEntries(2, "second");
        source.AddRange(first);
        var events = new List<NotifyCollectionChangedEventArgs>();
        source.CollectionChanged += (_, e) => events.Add(e);

        source.AddRange(second);
        source.AddRange([]);

        var change = Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Add, change.Action);
        Assert.Equal(3, change.NewStartingIndex);
        Assert.Equal(second, change.NewItems!.Cast<FileHistoryEntry>().ToArray());
        Assert.Equal([.. first, .. second], source.ToArray());
    }

    [Fact]
    public void IndexOfSha_MatchesExactFullShaOnly()
    {
        var sha40 = new string('a', 40);
        var sha64 = new string('b', 64);
        var upper = new string('C', 40);
        var entries = new[]
        {
            Entry(sha40),
            Entry(sha64),
            Entry(upper),
        };
        var source = new FileHistoryEntriesSource();
        source.AddRange(entries);

        Assert.Equal(0, source.IndexOfSha(sha40));
        Assert.Equal(1, source.IndexOfSha(sha64));
        Assert.Equal(2, source.IndexOfSha(upper));
        Assert.Equal(-1, source.IndexOfSha(sha40[..7]));
        Assert.Equal(-1, source.IndexOfSha(sha40.ToUpperInvariant()));
        Assert.Equal(-1, source.IndexOfSha(upper.ToLowerInvariant()));
        Assert.Equal(-1, source.IndexOfSha(new string('d', 40)));
        Assert.Equal(-1, source.IndexOfSha(string.Empty));
    }

    [Fact]
    public void IndexOfSha_IgnoresEmptyShasAndKeepsTheFirstDuplicate()
    {
        var source = new FileHistoryEntriesSource();
        source.AddRange(
        [
            Entry(string.Empty),
            Entry("same"),
            Entry("same"),
        ]);

        Assert.Equal(3, source.Count);
        Assert.Equal(-1, source.IndexOfSha(string.Empty));
        Assert.Equal(1, source.IndexOfSha("same"));
    }

    [Fact]
    public void Replace_RaisesOneResetAndRebuildsIndex()
    {
        var source = new FileHistoryEntriesSource();
        source.AddRange([Entry("old"), Entry("older")]);
        var events = new List<NotifyCollectionChangedEventArgs>();
        source.CollectionChanged += (_, e) => events.Add(e);
        var replacement = new[] { Entry("new-a"), Entry("new-b") };

        source.Replace(replacement);

        Assert.Equal(NotifyCollectionChangedAction.Reset, Assert.Single(events).Action);
        Assert.Equal(replacement, source.ToArray());
        Assert.Equal(-1, source.IndexOfSha("old"));
        Assert.Equal(0, source.IndexOfSha("new-a"));
        Assert.Equal(1, source.IndexOfSha("new-b"));

        source.Replace([]);
        Assert.Equal(2, events.Count);
        Assert.All(events, change => Assert.Equal(NotifyCollectionChangedAction.Reset, change.Action));
        Assert.Empty(source);
        Assert.Equal(-1, source.IndexOfSha("new-a"));
    }

    [Fact]
    public void Release_ClearsWithoutEvent_AndIsRepeatable()
    {
        var source = new FileHistoryEntriesSource();
        source.AddRange([Entry("a"), Entry("b")]);
        var events = new List<NotifyCollectionChangedEventArgs>();
        source.CollectionChanged += (_, e) => events.Add(e);

        source.Release();
        source.Release();

        Assert.Empty(events);
        Assert.Empty(source);
        Assert.Equal(-1, source.IndexOfSha("a"));

        source.AddRange([Entry("c")]);
        Assert.Empty(events);
        Assert.Single(source);
    }

    [Fact]
    public void InterfaceMutations_AreNotSupported_AndReadOperationsWork()
    {
        var first = Entry("a");
        var second = Entry("b");
        var source = new FileHistoryEntriesSource();
        source.AddRange([first, second]);
        IList<FileHistoryEntry> generic = source;
        IList nonGeneric = source;

        Assert.Contains(second, source);
        Assert.Equal(1, source.IndexOf(second));
        Assert.True(nonGeneric.Contains(second));
        Assert.Equal(1, nonGeneric.IndexOf(second));
        Assert.Equal(-1, nonGeneric.IndexOf("not an entry"));

        var copy = new FileHistoryEntry[2];
        source.CopyTo(copy, 0);
        Assert.Equal([first, second], copy);
        var arrayCopy = new object[2];
        nonGeneric.CopyTo(arrayCopy, 0);
        Assert.Equal([first, second], arrayCopy.Cast<FileHistoryEntry>().ToArray());

        Assert.Throws<NotSupportedException>(() => generic.Add(first));
        Assert.Throws<NotSupportedException>(() => generic.Insert(0, first));
        Assert.Throws<NotSupportedException>(() => generic.Remove(first));
        Assert.Throws<NotSupportedException>(() => generic.RemoveAt(0));
        Assert.Throws<NotSupportedException>(() => generic.Clear());
        Assert.Throws<NotSupportedException>(() => generic[0] = second);
        Assert.Throws<NotSupportedException>(() => nonGeneric.Add(first));
        Assert.Throws<NotSupportedException>(() => nonGeneric.Insert(0, first));
        Assert.Throws<NotSupportedException>(() => nonGeneric.Remove(first));
        Assert.Throws<NotSupportedException>(() => nonGeneric.RemoveAt(0));
        Assert.Throws<NotSupportedException>(() => nonGeneric.Clear());
        Assert.Throws<NotSupportedException>(() => nonGeneric[0] = second);
    }

    private static FileHistoryEntry[] CreateEntries(int count, string prefix = "sha")
    {
        var entries = new FileHistoryEntry[count];
        for (var i = 0; i < count; i++)
        {
            entries[i] = Entry($"{prefix}-{i:D3}", $"Commit {i}");
        }

        return entries;
    }

    private static FileHistoryEntry Entry(string sha, string subject = "Subject") =>
        new(sha, sha.Length > 7 ? sha[..7] : sha, subject, "Author", "Today", DateTimeOffset.UnixEpoch, "file.txt");
}
