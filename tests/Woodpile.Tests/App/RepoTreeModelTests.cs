using System.Collections.Specialized;
using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class RepoTreeModelTests
{
    [Fact]
    public void Cache_OverCapacity_RemovesTheLeastRecentlyUsedEntry()
    {
        var cache = new RepoTreeCache(2);
        cache.Set("a", []);
        cache.Set("b", []);
        Assert.True(cache.TryGet("a", out _));

        cache.Set("c", []);

        Assert.True(cache.TryGet("a", out _));
        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("c", out _));
        Assert.Equal(2, cache.Count);
    }

    [Fact]
    public void Cache_Clear_RemovesEverything()
    {
        var cache = new RepoTreeCache();
        cache.Set("a", []);

        cache.Clear();

        Assert.Equal(0, cache.Count);
        Assert.False(cache.TryGet("a", out _));
    }

    [Fact]
    public void RowsSource_InsertAndRemoveRange_RaiseOneEventEach()
    {
        var source = new RepoTreeRowsSource();
        var events = new List<NotifyCollectionChangedEventArgs>();
        source.CollectionChanged += (_, e) => events.Add(e);
        source.Replace([Row("a", 0)]);

        source.InsertRange(1, [Row("b", 1), Row("c", 1), Row("d", 1)]);
        source.RemoveRange(1, 3);

        Assert.Equal(
            [NotifyCollectionChangedAction.Reset, NotifyCollectionChangedAction.Add, NotifyCollectionChangedAction.Remove],
            events.Select(e => e.Action));
        Assert.Equal(3, events[1].NewItems!.Count);
        Assert.Equal(1, events[1].NewStartingIndex);
        Assert.Equal(3, events[2].OldItems!.Count);
        Assert.Single(source);
    }

    [Fact]
    public void RowsSource_Release_DropsRowsAndListeners()
    {
        var source = new RepoTreeRowsSource();
        var raised = 0;
        source.CollectionChanged += (_, _) => raised++;
        source.Replace([Row("a", 0)]);

        source.Release();
        source.InsertRange(0, [Row("b", 0)]);

        Assert.Equal(1, raised);
    }

    [Theory]
    [InlineData(TreeEntryKind.Tree, null, "Folder")]
    [InlineData(TreeEntryKind.Blob, 512L, "File, 512 B")]
    [InlineData(TreeEntryKind.Blob, 1536L, "File, 1.5 KB")]
    [InlineData(TreeEntryKind.Blob, 3355443L, "File, 3.2 MB")]
    [InlineData(TreeEntryKind.Symlink, 5L, "Symbolic link")]
    public void Row_Details_DescribeTheKind(TreeEntryKind kind, long? size, string expected)
    {
        var row = new RepoTreeRow(new TreeEntry("100644", kind, "abc", size, "x"), "x", 0);

        Assert.Equal(expected, row.Details);
    }

    [Fact]
    public void Row_Submodule_ShowsShortCommitAndIsNotAFolder()
    {
        var row = new RepoTreeRow(new TreeEntry("160000", TreeEntryKind.Submodule, "0123456789abcdef", null, "vendor"), "vendor", 0);

        Assert.False(row.IsFolder);
        Assert.True(row.IsSubmodule);
        Assert.Equal("0123456", row.ShortOid);
        Assert.Equal("Submodule at 0123456", row.Details);
    }

    [Fact]
    public void Row_Expand_UpdatesChevrons()
    {
        var row = Row("src", 0, TreeEntryKind.Tree);
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.True(row.ShowCollapsedChevron);

        row.IsExpanded = true;

        Assert.True(row.ShowExpandedChevron);
        Assert.False(row.ShowCollapsedChevron);
        Assert.Contains(nameof(RepoTreeRow.ShowExpandedChevron), changed);
    }

    private static RepoTreeRow Row(string name, int depth, TreeEntryKind kind = TreeEntryKind.Blob) =>
        new(new TreeEntry("100644", kind, "oid", 1, name), name, depth);
}
