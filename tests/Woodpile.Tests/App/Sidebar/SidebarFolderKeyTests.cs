using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class SidebarFolderKeyTests
{
    [Theory]
    [InlineData(RefTreeSection.Heads, "feature", "heads/feature")]
    [InlineData(RefTreeSection.Remotes, "origin/feature/x", "remotes/origin/feature/x")]
    [InlineData(RefTreeSection.Tags, "release/1.2", "tags/release/1.2")]
    public void Format_AndParse_RoundTripEverySectionWithSlashesInThePath(
        RefTreeSection section,
        string path,
        string text)
    {
        var key = new SidebarFolderKey(section, path);

        Assert.Equal(text, key.Format());
        Assert.Equal(text, key.ToString());
        Assert.Equal(key, SidebarFolderKey.Parse(text));
        Assert.True(SidebarFolderKey.TryParse(text, out var parsed));
        Assert.Equal(key, parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("heads")]
    [InlineData("other/a")]
    [InlineData("/a")]
    [InlineData("Heads/a")]
    public void TryParse_UnknownPrefixOrMissingPath_ReturnsFalse(string text)
    {
        Assert.False(SidebarFolderKey.TryParse(text, out _));
        Assert.Throws<ArgumentException>(() => SidebarFolderKey.Parse(text));
    }

    [Fact]
    public void Format_UnknownSection_Throws()
    {
        var key = new SidebarFolderKey((RefTreeSection)99, "a");

        Assert.Throws<ArgumentOutOfRangeException>(() => key.Format());
        Assert.Throws<ArgumentOutOfRangeException>(() => key.ToString());
    }
}
