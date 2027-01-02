using Woodpile.App.ViewModels;
using Woodpile.Git.Blame;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class BlameFilesViewModelTests
{
    [Theory]
    [InlineData(FileChangeStatus.Modified, false, "a.txt", null)]
    [InlineData(FileChangeStatus.Added, true, "a.txt", null)]
    [InlineData(FileChangeStatus.Deleted, true, "a.txt", BlameTargetRule.Head)]
    public void Change_HasATarget(FileChangeStatus status, bool isStaged, string path, string? sha)
    {
        var (target, reason) = BlameTargetRule.For(new FileChangeItem("a.txt", null, status, isStaged));

        Assert.Equal(new BlameTarget(path, sha), target);
        Assert.Null(reason);
    }

    [Fact]
    public void Change_WithoutHistory_HasAReason()
    {
        var deleted = new FileChangeItem("a.txt", null, FileChangeStatus.Deleted, IsStaged: false);
        var added = deleted with { Status = FileChangeStatus.Added, IsStaged = true };

        Assert.Equal("The file is not tracked yet.", BlameTargetRule.For(deleted with { Status = FileChangeStatus.Untracked }).Reason);
        Assert.Equal("The file was never committed.", BlameTargetRule.For(deleted, added).Reason);
        Assert.Equal("Blame is not available for a submodule.", BlameTargetRule.For(added with { IsSubmodule = true }).Reason);
    }

    [Fact]
    public void Change_DeletedAfterAStagedRename_UsesTheOldPath()
    {
        var deleted = new FileChangeItem("new.txt", null, FileChangeStatus.Deleted, IsStaged: false);
        var renamed = new FileChangeItem("new.txt", "old.txt", FileChangeStatus.Renamed, IsStaged: true);

        Assert.Equal(new BlameTarget("old.txt", BlameTargetRule.Head), BlameTargetRule.For(deleted, renamed).Target);
    }

    [Fact]
    public void CommitFile_UsesTheCommitOrItsParent()
    {
        var file = new CommitFileItem("a.txt", null, "M  a.txt", FileChangeStatus.Modified);
        var deleted = file with { Status = FileChangeStatus.Deleted };

        Assert.Equal(new BlameTarget("a.txt", "abc"), BlameTargetRule.For(file, "abc", comparing: false).Target);
        Assert.Equal(new BlameTarget("a.txt", "abc^"), BlameTargetRule.For(deleted, "abc", comparing: false).Target);
        Assert.Null(BlameTargetRule.For(deleted, "abc", comparing: true).Target);
        Assert.Null(BlameTargetRule.For(file with { Kind = TreeEntryKind.Submodule }, "abc", comparing: false).Target);
    }

    [Fact]
    public void Changes_ShowOneRowForAPath_WithTheUnstagedChange()
    {
        var files = BlameFilesViewModel.ForChanges(
            [new FileChangeItem("b.txt", null, FileChangeStatus.Added, IsStaged: true)],
            [
                new FileChangeItem("b.txt", null, FileChangeStatus.Modified, IsStaged: false),
                new FileChangeItem("a.txt", null, FileChangeStatus.Modified, IsStaged: false),
            ]);

        Assert.Equal(["Modified a.txt", "Modified b.txt"], files.Select(file => file.ToString()));
    }

    [Fact]
    public void List_MovesBetweenItsEnds_AndRemembersAnotherFile()
    {
        var files = new BlameFilesViewModel();
        var chosen = new List<string>();
        files.Chosen += file => chosen.Add(file.Path);

        files.Show(BlameFilesViewModel.ForChanges([], [Modified("a"), Modified("b")]), "a", fromChanges: true);

        Assert.False(files.PreviousCommand.CanExecute(null));
        Assert.Null(files.MovedTo);
        files.NextCommand.Execute(null);
        Assert.Equal("2/2", files.Position);
        Assert.False(files.NextCommand.CanExecute(null));
        Assert.Equal("b", files.MovedTo);
        Assert.Equal(["b"], chosen);
    }

    [Fact]
    public void Refresh_KeepsTheShownFile_AlsoWhenItLeftChanges()
    {
        var files = new BlameFilesViewModel();
        files.Chosen += _ => Assert.Fail("A refresh chooses no file.");
        files.Show(BlameFilesViewModel.ForChanges([], [Modified("a"), Modified("b"), Modified("c")]), "b", fromChanges: true);

        files.RefreshChanges([], [Modified("c"), Modified("d")]);

        Assert.Equal(["b", "c", "d"], files.Items.Select(file => file.Path));
        Assert.Equal("b", files.Selected?.Path);
    }

    private static FileChangeItem Modified(string path) => new(path, null, FileChangeStatus.Modified, IsStaged: false);
}
