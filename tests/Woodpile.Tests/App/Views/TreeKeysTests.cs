using Avalonia.Input;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;

namespace Woodpile.Tests.App;

public sealed class TreeKeysTests
{
    // The rows of the list: an open folder with a closed folder and a file, and a file with no folder.
    private static readonly ITreeRow[] Rows =
    [
        new FileFolderRow("open", "open", 0, 2, isExpanded: true),
        new FileFolderRow("open/closed", "closed", 1, 1, isExpanded: false),
        new CommitFileRow(null!, "file", 1, isInTree: true),
        new CommitFileRow(null!, "top", 0, isInTree: true),
    ];

    [Theory]
    [InlineData(0, Key.Right, TreeKeyAction.Select, 1)]
    [InlineData(0, Key.Left, TreeKeyAction.Collapse, 0)]
    [InlineData(0, Key.Enter, TreeKeyAction.Collapse, 0)]
    [InlineData(1, Key.Right, TreeKeyAction.Expand, 1)]
    [InlineData(1, Key.Left, TreeKeyAction.Select, 0)]
    [InlineData(1, Key.Enter, TreeKeyAction.Expand, 1)]
    [InlineData(2, Key.Right, TreeKeyAction.None, 2)]
    [InlineData(2, Key.Left, TreeKeyAction.Select, 0)]
    [InlineData(2, Key.Enter, TreeKeyAction.None, 2)]
    [InlineData(3, Key.Left, TreeKeyAction.None, 3)]
    [InlineData(0, Key.Down, TreeKeyAction.None, 0)]
    [InlineData(0, Key.Space, TreeKeyAction.None, 0)]
    public void ActionFor_GivesTheActionAndItsRow(int row, Key key, TreeKeyAction action, int target)
    {
        var source = new TreeRowsSource<ITreeRow>();
        source.Replace(Rows);

        var result = TreeKeys.ActionFor(source, Rows[row], key);

        Assert.Equal(action, result.Action);
        Assert.Same(Rows[target], result.Row);
    }

    [Fact]
    public void ActionFor_AnOpenFolderWithNoRows_DoesNothingOnRight()
    {
        var source = new TreeRowsSource<ITreeRow>();
        source.Replace([Rows[0], Rows[3]]);

        Assert.Equal(TreeKeyAction.None, TreeKeys.ActionFor(source, Rows[0], Key.Right).Action);
    }
}
