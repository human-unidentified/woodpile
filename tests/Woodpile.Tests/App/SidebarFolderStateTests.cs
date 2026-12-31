using System.Globalization;
using Woodpile.App.ViewModels;
using Woodpile.Platform.Storage;

namespace Woodpile.Tests.App;

public sealed class SidebarFolderStateTests
{
    private static SidebarFolderState State(string[]? expanded = null, string[]? collapsed = null) =>
        new(new Settings.SidebarFolderSettings { Expanded = [.. expanded ?? []], Collapsed = [.. collapsed ?? []] });

    private static SidebarFolderKey Key(RefTreeSection section, string path) => new(section, path);

    [Theory]
    [InlineData(RefTreeSection.Heads, "a", true)]
    [InlineData(RefTreeSection.Heads, "a/b", true)]
    [InlineData(RefTreeSection.Remotes, "origin", true)]
    [InlineData(RefTreeSection.Remotes, "origin/a", false)]
    [InlineData(RefTreeSection.Tags, "a", false)]
    public void NoSavedKeys_UsesTheDefaultOfTheSection(RefTreeSection section, string path, bool expanded)
    {
        var state = State();
        var key = Key(section, path);

        Assert.Null(state.Saved(key));
        Assert.Equal(expanded, state.IsExpanded(key));
    }

    [Fact]
    public void SavedKey_OverridesTheDefault_AndSettingTheDefaultRemovesIt()
    {
        var state = State(expanded: ["tags/a"], collapsed: ["heads/a"]);

        Assert.True(state.IsExpanded(Key(RefTreeSection.Tags, "a")));
        Assert.False(state.IsExpanded(Key(RefTreeSection.Heads, "a")));
        Assert.True(state.Set(Key(RefTreeSection.Tags, "a"), false));
        Assert.True(state.Set(Key(RefTreeSection.Heads, "a"), true));
        Assert.Null(state.Saved(Key(RefTreeSection.Tags, "a")));
        Assert.True(state.ToSettings().IsEmpty);
    }

    [Fact]
    public void Set_WhenNothingChanges_ReturnsFalse()
    {
        var state = State(collapsed: ["heads/a"]);

        Assert.False(state.Set(Key(RefTreeSection.Heads, "a"), false));
        Assert.False(state.Set(Key(RefTreeSection.Tags, "a"), false));
    }

    [Fact]
    public void ExpandFoldersOf_ExpandsOnlyTheFoldersOfTheName()
    {
        var state = State(collapsed: ["heads/a", "heads/a/b"]);

        Assert.True(state.ExpandFoldersOf("a/b/c", RefTreeSection.Heads));
        Assert.True(state.IsExpanded(Key(RefTreeSection.Heads, "a")));
        Assert.True(state.IsExpanded(Key(RefTreeSection.Heads, "a/b")));
        Assert.False(state.IsExpanded(Key(RefTreeSection.Tags, "a")));
        Assert.False(state.ExpandFoldersOf("a/b/c", RefTreeSection.Heads));
    }

    [Fact]
    public void Prune_DropsMissingKeysAndKeepsTheOthers()
    {
        var state = State(expanded: ["tags/old", "tags/new"], collapsed: ["heads/a"]);

        state.Prune(new HashSet<SidebarFolderKey> { Key(RefTreeSection.Tags, "new"), Key(RefTreeSection.Heads, "a") });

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
            state.Set(Key(RefTreeSection.Heads, i.ToString(CultureInfo.InvariantCulture)), false);
        }

        var saved = state.ToSettings().Collapsed;
        Assert.Equal(SidebarFolderState.MaxKeys, saved.Count);
        Assert.DoesNotContain("heads/0", saved);
        Assert.Contains("heads/1", saved);
        Assert.False(state.IsExpanded(Key(RefTreeSection.Heads, "0")));
    }

    [Fact]
    public void KeyInBothLists_IsCollapsed_AndUnknownPrefixIsIgnored()
    {
        var state = State(expanded: ["tags/a", "other/a"], collapsed: ["tags/a"]);

        Assert.False(SidebarFolderKey.TryParse("other/a", out _));
        Assert.False(state.IsExpanded(Key(RefTreeSection.Tags, "a")));
        Assert.Null(state.Saved(Key(RefTreeSection.Tags, "a")));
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
        copy.Set(Key(RefTreeSection.Heads, "a"), true);
        copy.Set(Key(RefTreeSection.Tags, "b"), true);

        Assert.False(state.IsExpanded(Key(RefTreeSection.Heads, "a")));
        Assert.Null(state.Saved(Key(RefTreeSection.Tags, "b")));
    }
}
