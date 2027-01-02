using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class SelectedCommitMarkTests
{
    [Fact]
    public void Mark_DoesNotChangeTheRowIdentity()
    {
        var row = new BranchItem("main", false);
        var marked = new BranchItem("main", false) { CommitMark = new(true) };

        Assert.Equal(row, marked);
        Assert.Equal(row.GetHashCode(), marked.GetHashCode());
    }

    [Fact]
    public void CopyOfARow_SharesTheMark_AndAChangeIsReported()
    {
        var row = new BranchItem("main", false);
        var copy = row with { Ahead = 1 };
        var changed = 0;
        copy.CommitMark.PropertyChanged += (_, _) => changed++;

        row.CommitMark.IsAtSelectedCommit = true;
        row.CommitMark.IsAtSelectedCommit = true;

        Assert.True(copy.CommitMark.IsAtSelectedCommit);
        Assert.Equal(1, changed);
    }
}
