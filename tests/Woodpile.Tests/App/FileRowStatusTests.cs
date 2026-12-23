using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class FileRowStatusTests
{
    [Theory]
    [InlineData('M', "Modified")]
    [InlineData('A', "Added")]
    [InlineData('D', "Deleted")]
    [InlineData('R', "Renamed")]
    [InlineData('C', "Copied")]
    [InlineData('T', "Type changed")]
    [InlineData('U', "Conflict")]
    [InlineData('?', "Untracked")]
    public void StatusName_SaysTheStatusInWords(char status, string expected)
    {
        var row = Row(status);

        Assert.Equal(expected, row.StatusName);
        Assert.Equal($"{expected} a.txt", row.ToString());
    }

    [Theory]
    [InlineData('?', true, false)]
    [InlineData('U', false, true)]
    [InlineData('A', false, false)]
    [InlineData('M', false, false)]
    public void UntrackedAndConflict_HaveTheirOwnIcon(char status, bool isUntracked, bool isInConflict)
    {
        var row = Row(status);

        Assert.Equal(isUntracked, row.IsUntracked);
        Assert.Equal(isInConflict, row.IsInConflict);
    }

    private static ChangeFileRow Row(char status) =>
        new(new FileChangeItem("a.txt", null, status, false), "a.txt", 0, true);
}
