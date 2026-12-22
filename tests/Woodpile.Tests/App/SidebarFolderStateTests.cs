using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;

namespace Woodpile.Tests.App;

public sealed class SidebarFolderStateTests
{
    private static SidebarFolderState State(string[]? expanded = null, string[]? collapsed = null) =>
        new(new Settings.SidebarFolderSettings { Expanded = [.. expanded ?? []], Collapsed = [.. collapsed ?? []] });

    [Theory]
    [InlineData("heads/a", true)]
    [InlineData("heads/a/b", true)]
    [InlineData("remotes/origin", true)]
    [InlineData("remotes/origin/a", false)]
    [InlineData("tags/a", false)]
    public void NoSavedKeys_UsesTheDefaultOfTheSection(string key, bool expanded)
    {
        var state = State();

        Assert.Null(state.Saved(key));
        Assert.Equal(expanded, state.IsExpanded(key));
    }

    [Fact]
    public void SavedKey_OverridesTheDefault_AndSettingTheDefaultRemovesIt()
    {
        var state = State(expanded: ["tags/a"], collapsed: ["heads/a"]);

        Assert.True(state.IsExpanded("tags/a"));
        Assert.False(state.IsExpanded("heads/a"));
        Assert.True(state.Set("tags/a", false));
        Assert.True(state.Set("heads/a", true));
        Assert.Null(state.Saved("tags/a"));
        Assert.True(state.ToSettings().IsEmpty);
    }

    [Fact]
    public void Set_WhenNothingChanges_ReturnsFalse()
    {
        var state = State(collapsed: ["heads/a"]);

        Assert.False(state.Set("heads/a", false));
        Assert.False(state.Set("tags/a", false));
    }

    [Fact]
    public void ExpandFoldersOf_ExpandsOnlyTheFoldersOfTheName()
    {
        var state = State(collapsed: ["heads/a", "heads/a/b"]);

        Assert.True(state.ExpandFoldersOf("a/b/c", RefTreeSection.Heads));
        Assert.True(state.IsExpanded("heads/a"));
        Assert.True(state.IsExpanded("heads/a/b"));
        Assert.False(state.IsExpanded("tags/a"));
        Assert.False(state.ExpandFoldersOf("a/b/c", RefTreeSection.Heads));
    }

    [Fact]
    public void Prune_DropsMissingKeysAndKeepsTheOthers()
    {
        var state = State(expanded: ["tags/old", "tags/new"], collapsed: ["heads/a"]);

        state.Prune(new HashSet<string> { "tags/new", "heads/a" });

        var saved = state.ToSettings();
        Assert.Equal(["tags/new"], saved.Expanded);
        Assert.Equal(["heads/a"], saved.Collapsed);
    }

    [Fact]
    public void MoreKeysThanTheLimit_DropsTheOldest()
    {
        var state = State();

        for (var i = 0; i <= SidebarFolderState.MaxKeys; i++)
        {
            state.Set($"heads/{i}", false);
        }

        var saved = state.ToSettings().Collapsed;
        Assert.Equal(SidebarFolderState.MaxKeys, saved.Count);
        Assert.DoesNotContain("heads/0", saved);
        Assert.Contains("heads/1", saved);
        Assert.False(state.IsExpanded("heads/0"));
    }

    [Fact]
    public void KeyInBothLists_IsCollapsed_AndUnknownPrefixIsIgnored()
    {
        var state = State(expanded: ["tags/a", "other/a"], collapsed: ["tags/a"]);

        Assert.False(state.IsExpanded("tags/a"));
        Assert.Null(state.Saved("other/a"));
        Assert.False(state.Set("other/a", false));
        Assert.True(state.ToSettings().IsEmpty);
    }

    [Fact]
    public void NullOrEmptyLists_GiveAnEmptyState()
    {
        var state = new SidebarFolderState(new Settings.SidebarFolderSettings { Expanded = null!, Collapsed = null! });

        Assert.True(state.ToSettings().IsEmpty);
    }

    [Fact]
    public void Clone_DoesNotChangeTheOriginal()
    {
        var state = State(collapsed: ["heads/a"]);

        var copy = state.Clone();
        copy.Set("heads/a", true);
        copy.Set("tags/b", true);

        Assert.False(state.IsExpanded("heads/a"));
        Assert.Null(state.Saved("tags/b"));
    }
}
