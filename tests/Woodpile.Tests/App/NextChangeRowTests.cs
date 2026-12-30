using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class NextChangeRowTests
{
    [Theory]
    [InlineData("a", "b")]
    [InlineData("b", "c")]
    [InlineData("d", "c")]
    [InlineData("b,c", "d")]
    [InlineData("a,c", "d")]
    [InlineData("c,d", "b")]
    [InlineData("a,b,c,d", null)]
    [InlineData("other", null)]
    public void GivesTheFileBelowElseTheFileAbove(string leaving, string? expected)
    {
        var rows = new TreeRowsSource<ITreeRow>();
        rows.Replace([File("a"), new FileFolderRow("folder", "folder", 0, 2, true, false), File("b"), File("c"), File("d")]);

        Assert.Equal(expected, NextChangeRow.KeyAfter(rows, leaving.Split(',').Select(Item)));
    }

    private static ChangeFileRow File(string path) => new(Item(path), path, 0, true);

    private static FileChangeItem Item(string path) => new(path, null, FileChangeStatus.Modified, false);
}
