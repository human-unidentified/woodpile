using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class FileRowStatusTests
{
    [Theory]
    [InlineData(FileChangeStatus.Modified, "M", "Modified")]
    [InlineData(FileChangeStatus.Added, "A", "Added")]
    [InlineData(FileChangeStatus.Deleted, "D", "Deleted")]
    [InlineData(FileChangeStatus.Renamed, "R", "Renamed")]
    [InlineData(FileChangeStatus.Copied, "C", "Copied")]
    [InlineData(FileChangeStatus.TypeChanged, "T", "Type changed")]
    [InlineData(FileChangeStatus.Unmerged, "U", "Conflict")]
    [InlineData(FileChangeStatus.Untracked, "?", "Untracked")]
    public void StatusName_SaysTheStatusInWords(FileChangeStatus status, string letter, string expected)
    {
        var row = Row(status);

        Assert.Equal(letter, row.File.StatusText);
        Assert.Equal(expected, row.StatusName);
        Assert.Equal($"{expected} a.txt", row.ToString());
    }

    [Theory]
    [InlineData(FileChangeStatus.Untracked, true, false)]
    [InlineData(FileChangeStatus.Unmerged, false, true)]
    [InlineData(FileChangeStatus.Added, false, false)]
    [InlineData(FileChangeStatus.Modified, false, false)]
    public void UntrackedAndConflict_HaveTheirOwnIcon(FileChangeStatus status, bool isUntracked, bool isInConflict)
    {
        var row = Row(status);

        Assert.Equal(isUntracked, row.IsUntracked);
        Assert.Equal(isInConflict, row.IsInConflict);
    }

    [Fact]
    public void UnknownStatus_IsRejectedInsteadOfLookingLikeModified()
    {
        var unknown = (FileChangeStatus)99;
        var row = Row(unknown);

        Assert.Throws<ArgumentOutOfRangeException>(() => FileStatusName.Letter(unknown));
        Assert.Throws<ArgumentOutOfRangeException>(() => FileStatusName.Of(unknown));
        Assert.Throws<ArgumentOutOfRangeException>(() => row.StatusName);
        Assert.Throws<ArgumentOutOfRangeException>(() => row.File.StatusText);
        Assert.Throws<ArgumentOutOfRangeException>(() => row.File.Label);
        Assert.False(row.File.IsModified);
        Assert.False(row.File.IsAdded);
        Assert.False(row.File.IsDeleted);
        Assert.False(row.File.IsRenamed);
    }

    private static ChangeFileRow Row(FileChangeStatus status) =>
        new(new FileChangeItem("a.txt", null, status, false), "a.txt", 0, true);
}
