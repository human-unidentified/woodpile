using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;

namespace Woodpile.Tests.App;

public sealed class SidebarExpandAllTests
{
    private static SidebarFolderState Empty() => new(new Settings.SidebarFolderSettings());

    [Fact]
    public void FolderKeysUnder_ReturnsTheFolderAndTheFoldersInsideIt()
    {
        var names = new[] { "origin/a/b/c", "origin/a/d", "origin/ab/x", "upstream/a/b/c" };

        var keys = RefTreeBuilder.FolderKeysUnder(names, RefTreeSection.Remotes, "origin/a");

        Assert.Equal(["remotes/origin/a", "remotes/origin/a/b"], keys.Select(key => key.Format()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FolderKeysUnder_AFolderWithOnlyLeaves_ReturnsItself()
    {
        var keys = RefTreeBuilder.FolderKeysUnder(["v/1", "v/2"], RefTreeSection.Tags, "v");

        Assert.Equal(["tags/v"], keys.Select(key => key.Format()));
    }

    [Fact]
    public void SetAll_ChangesEveryFolderAndReportsOnlyARealChange()
    {
        var state = Empty();
        SidebarFolderKey[] keys =
        [
            new(RefTreeSection.Remotes, "origin"),
            new(RefTreeSection.Remotes, "origin/a"),
            new(RefTreeSection.Remotes, "origin/a/b"),
        ];

        Assert.True(state.SetAll(keys, true));
        Assert.All(keys, key => Assert.True(state.IsExpanded(key)));
        Assert.False(state.SetAll(keys, true));

        Assert.True(state.SetAll(keys, false));
        Assert.All(keys, key => Assert.False(state.IsExpanded(key)));
        // The inner folders are closed by default, so only the remote root is saved.
        Assert.Equal(["remotes/origin"], state.ToSettings().Collapsed);
    }

    [Fact]
    public void SetAll_AboveTheLimit_KeepsAllFoldersOpenAndSavesTheOuterOnes()
    {
        var state = Empty();
        var keys = new List<SidebarFolderKey> { new(RefTreeSection.Tags, "release") };
        keys.AddRange(Enumerable.Range(0, SidebarFolderState.MaxKeys)
            .Select(i => new SidebarFolderKey(RefTreeSection.Tags, $"release/{i}")));

        state.SetAll(keys, true);

        Assert.All(keys, key => Assert.True(state.IsExpanded(key)));
        var saved = state.ToSettings().Expanded;
        Assert.Equal(SidebarFolderState.MaxKeys, saved.Count);
        Assert.Contains("tags/release", saved);
    }

    [Fact]
    public void ExpandedKeys_GiveOneContiguousRangeBelowTheFolder()
    {
        string[] names = ["origin/a/b/c", "origin/a/d", "origin/e"];
        var state = Empty();
        state.SetAll(RefTreeBuilder.FolderKeysUnder(names, RefTreeSection.Remotes, "origin"), true);

        var rows = RefTreeBuilder.Build(names, RefTreeSection.Remotes, true, string.Empty, new HashSet<string>(), state.Saved);

        Assert.Equal(["origin", "a", "b", "c", "d", "e"], rows.Select(row => row.Label));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BlockedReasons_SayWhyOnlyWhenNothingWouldChange(bool nothingToDo)
    {
        Assert.Equal(nothingToDo, DisabledActionRules.ExpandAllBlockedReason(nothingToDo) is not null);
        Assert.Equal(nothingToDo, DisabledActionRules.CollapseAllBlockedReason(nothingToDo) is not null);
    }

    [Fact]
    public void ToggleTooltip_SaysWhatAClickDoes()
    {
        Assert.StartsWith("Show local branches as a flat list.", BranchTreeToggle.Tooltip(true));
        Assert.StartsWith("Show local branches as folders.", BranchTreeToggle.Tooltip(false));
    }
}
