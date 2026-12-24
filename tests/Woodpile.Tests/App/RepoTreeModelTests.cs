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
