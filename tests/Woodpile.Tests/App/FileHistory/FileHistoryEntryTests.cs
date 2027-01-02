using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class FileHistoryEntryTests
{
    private static FileHistoryEntry Entry(string path, string? oldPath = null) =>
        new("0123456789abcdef", "0123456", "Rename a file", "Example Author", "2 days ago",
            DateTimeOffset.UnixEpoch, path, oldPath);

    [Fact]
    public void Rename_ShowsOldAndNewPath_AndKeepsTheOriginalPaths()
    {
        var entry = Entry("src/new.cs", "src/old.cs");

        Assert.True(entry.IsRenamed);
        Assert.Equal("src/old.cs \u2192 src/new.cs", entry.PathDisplay);
        Assert.Equal(entry.PathDisplay, entry.PathToolTip);
        Assert.Equal("src/new.cs", entry.Path);
        Assert.Equal("src/old.cs", entry.OldPath);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("src/new.cs")]
    public void SameOrMissingOldPath_IsNotARename(string? oldPath)
    {
        var entry = Entry("src/new.cs", oldPath);

        Assert.False(entry.IsRenamed);
        Assert.Equal("src/new.cs", entry.PathDisplay);
        Assert.Equal("src/new.cs", entry.PathToolTip);
    }

    [Fact]
    public void ControlCharacters_AreEscapedOnlyForDisplay()
    {
        var path = "dir/a\tb\nc\rd\u0000e\u007F";
        var entry = Entry(path, "old/a\rb");

        Assert.True(entry.IsRenamed);
        Assert.Equal("old/a\\rb \u2192 dir/a\\tb\\nc\\rd\\u0000e\\u007F", entry.PathDisplay);
        Assert.Equal(entry.PathDisplay, entry.PathToolTip);
        Assert.Equal(path, entry.Path);
        Assert.Equal("old/a\rb", entry.OldPath);
        Assert.DoesNotContain('\n', entry.PathDisplay);
        Assert.DoesNotContain('\r', entry.PathDisplay);
        Assert.DoesNotContain('\t', entry.PathDisplay);
    }
}
