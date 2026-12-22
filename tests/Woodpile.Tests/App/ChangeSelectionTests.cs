using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class ChangeSelectionTests
{
    private static List<FileChangeItem> Files(int count, bool staged = false) =>
        Enumerable.Range(0, count).Select(i => new FileChangeItem($"file-{i:D5}.txt", null, '?', staged)).ToList();

    [Fact]
    public void InListOrder_AllSelectedInAnyOrder_ReturnsEveryFileInListOrder()
    {
        var files = Files(10_000);

        var selected = ChangeSelection.InListOrder(files, Enumerable.Reverse(files).ToList());

        Assert.Equal(files, selected);
    }

    [Fact]
    public void InListOrder_FarApartSelection_ReturnsOnlyThoseFiles()
    {
        var files = Files(10_000);
        List<FileChangeItem> picked = [files[9_999], files[4_001], files[4_000], files[4_002], files[0]];

        Assert.Equal(
            [files[0], files[4_000], files[4_001], files[4_002], files[9_999]],
            ChangeSelection.InListOrder(files, picked));
    }

    [Fact]
    public void InListOrder_NothingSelected_ReturnsNothing() =>
        Assert.Empty(ChangeSelection.InListOrder(Files(3), null));

    [Fact]
    public void Restore_KeepsThePathsThatAreStillThereAndAddsNoOther()
    {
        var old = Files(10);
        var fresh = Files(12).Where(item => item.Path != old[5].Path).ToList();

        var restored = ChangeSelection.Restore([old[2], old[5], old[9]], [], fresh);

        Assert.Equal([old[2].Path, old[9].Path], restored.Select(item => item.Path));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Restore_PartlyStagedFiles_StaysInTheSameList(bool staged)
    {
        var stagedFiles = Files(3, staged: true);
        var unstagedFiles = Files(3);
        var previous = staged ? stagedFiles : unstagedFiles;

        var restored = ChangeSelection.Restore([previous[0], previous[1]], stagedFiles, unstagedFiles);

        Assert.Equal([previous[0], previous[1]], restored);
    }

    [Fact]
    public void Restore_FilesThatMovedToTheOtherList_AreNotSelected() =>
        Assert.Empty(ChangeSelection.Restore(Files(3), Files(3, staged: true), []));

    [Fact]
    public void Restore_SingleSelection_LeavesItToTheCaller() =>
        Assert.Empty(ChangeSelection.Restore([Files(1)[0]], [], Files(1)));

    [Fact]
    public void IndexesOf_UsesThePathAndIgnoresTheStatus()
    {
        var files = Files(5);

        var indexes = ChangeSelection.IndexesOf(files, [files[3] with { Status = 'M' }, files[1]]);

        Assert.Equal([1, 3], indexes);
    }
}
