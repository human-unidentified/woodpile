using System.Collections.Specialized;
using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class TreeRowsSourceTests
{
    private sealed record Leaf(string Name, int Depth) : ITreeRow
    {
        public string Key => "leaf:" + Name;
    }

    private static SidebarFolderRow Folder(string key, int depth)
    {
        var folderKey = SidebarFolderKey.Parse(key);
        return new(folderKey, folderKey.Path, depth, true, false);
    }

    private static (TreeRowsSource<ITreeRow> Source, List<NotifyCollectionChangedEventArgs> Events) Create(params ITreeRow[] rows)
    {
        var source = new TreeRowsSource<ITreeRow>();
        source.Replace(rows);
        var events = new List<NotifyCollectionChangedEventArgs>();
        source.CollectionChanged += (_, e) => events.Add(e);
        return (source, events);
    }

    [Fact]
    public void InsertRange_RaisesOneAddEvent()
    {
        var (source, events) = Create(new Leaf("a", 0), new Leaf("d", 0));
        ITreeRow[] added = [new Leaf("b", 0), new Leaf("c", 0)];

        source.InsertRange(1, added);

        var change = Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Add, change.Action);
        Assert.Equal(1, change.NewStartingIndex);
        Assert.Equal(added, change.NewItems!.Cast<ITreeRow>());
        Assert.Equal(4, source.Count);
    }

    [Fact]
    public void RemoveRange_RaisesOneRemoveEvent()
    {
        var (source, events) = Create(new Leaf("a", 0), new Leaf("b", 0), new Leaf("c", 0));

        source.RemoveRange(1, 2);

        var change = Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Remove, change.Action);
        Assert.Equal(1, change.OldStartingIndex);
        Assert.Equal(new ITreeRow[] { new Leaf("b", 0), new Leaf("c", 0) }, change.OldItems!.Cast<ITreeRow>());
        Assert.Single(source);
    }

    [Fact]
    public void ReplaceAt_RaisesOneReplaceEvent()
    {
        var (source, events) = Create(new Leaf("a", 0), new Leaf("b", 0));

        source.ReplaceAt(1, new Leaf("c", 0));

        var change = Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Replace, change.Action);
        Assert.Equal(1, change.NewStartingIndex);
        Assert.Equal(new Leaf("b", 0), Assert.Single(change.OldItems!.Cast<ITreeRow>()));
        Assert.Equal(new Leaf("c", 0), Assert.Single(change.NewItems!.Cast<ITreeRow>()));
        Assert.Equal(new Leaf("c", 0), source.RowAt(1));
    }

    [Fact]
    public void Replace_RaisesOneResetEvent()
    {
        var (source, events) = Create(new Leaf("a", 0));

        source.Replace([new Leaf("b", 0), new Leaf("c", 0)]);

        Assert.Equal(NotifyCollectionChangedAction.Reset, Assert.Single(events).Action);
        Assert.Equal(2, source.Count);
    }

    [Fact]
    public void EmptyRange_RaisesNoEvent()
    {
        var (source, events) = Create(new Leaf("a", 0));

        source.InsertRange(0, []);
        source.RemoveRange(1, 0);

        Assert.Empty(events);
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    [InlineData(4, 1)]
    [InlineData(6, 0)]
    public void CountBelow_CountsTheRowsInsideAFolder(int index, int expected)
    {
        var (source, _) = Create(
            Folder("heads/a", 0),
            Folder("heads/a/b", 1),
            new Leaf("a/b/c", 2),
            new Leaf("a/d", 1),
            Folder("heads/e", 0),
            new Leaf("e/f", 1),
            new Leaf("g", 0));

        Assert.Equal(expected, source.CountBelow(index));
    }

    [Fact]
    public void ParentOf_IsTheNearestRowAboveWithASmallerDepth()
    {
        ITreeRow[] rows = [Folder("heads/a", 0), Folder("heads/a/b", 1), new Leaf("a/b/c", 2), new Leaf("a/d", 1), new Leaf("e", 0)];
        var (source, _) = Create(rows);

        Assert.Same(rows[1], source.ParentOf(rows[2]));
        Assert.Same(rows[0], source.ParentOf(rows[3]));
        Assert.Null(source.ParentOf(rows[4]));
        Assert.Null(source.ParentOf(new Leaf("not in the list", 1)));
    }

    [Fact]
    public void Release_DropsRowsAndListeners()
    {
        var (source, events) = Create(new Leaf("a", 0));

        source.Release();
        source.InsertRange(0, [new Leaf("b", 0), new Leaf("c", 0)]);

        Assert.Empty(events);
        Assert.Equal(2, source.Count);
    }

    [Fact]
    public void IndexOfKey_FindsFoldersAndLeavesByTheirOwnKeys()
    {
        var (source, _) = Create(new Leaf("heads/x", 0), Folder("heads/x", 0));

        Assert.Equal(1, source.IndexOfKey("heads/x"));
        Assert.Equal(0, source.IndexOfKey("leaf:heads/x"));
        Assert.Equal(-1, source.IndexOfKey("heads/y"));
    }
}
