using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.App;

public sealed class WorkingDiffSelectionStateTests
{
    [Fact]
    public void Select_countsChangedLinesOfTheCurrentFile()
    {
        var file = CreateFile();
        var state = Load(file);

        var count = state.Select([1, 2], file);

        Assert.Equal(2, count);
        Assert.Single(state.GetGroups(file));
    }

    [Fact]
    public void Reset_withNewDiff_dropsTheSelection()
    {
        var oldFile = CreateFile();
        var newFile = CreateFile();
        var state = Load(oldFile);
        state.Select([1, 2], oldFile);

        state.Reset(newFile, DiffSelectionMap.Flatten(newFile).Map);

        Assert.Empty(state.GetGroups(newFile));
        Assert.Equal(1, state.Select([1], newFile));
    }

    [Fact]
    public void GetGroups_forAnotherFile_returnsNothing()
    {
        var file = CreateFile();
        var state = Load(file);
        state.Select([1, 2], file);

        Assert.Empty(state.GetGroups(CreateFile()));
        Assert.Empty(state.GetGroups(null));
        Assert.Equal(0, state.Select([1, 2], CreateFile()));
    }

    [Fact]
    public void ClearSelection_dropsTheSelectionButKeepsTheDiff()
    {
        var file = CreateFile();
        var state = Load(file);
        state.Select([1, 2], file);

        state.ClearSelection();

        Assert.Empty(state.GetGroups(file));
        Assert.Equal(1, state.Select([1], file));
    }

    [Fact]
    public void HasSameContent_isTrueForEqualTextAndFalseForChangedText()
    {
        Assert.True(WorkingDiffSelectionState.HasSameContent(CreateFile(), CreateFile()));
        Assert.False(WorkingDiffSelectionState.HasSameContent(CreateFile(), CreateFile("changed")));
    }

    private static WorkingDiffSelectionState Load(DiffFile file)
    {
        var state = new WorkingDiffSelectionState();
        state.Reset(file, DiffSelectionMap.Flatten(file).Map);
        return state;
    }

    private static DiffFile CreateFile(string added = "new") => new(
        "a.txt",
        "a.txt",
        false,
        false,
        false,
        false,
        [
            new DiffHunk(
                "@@ -1,2 +1,2 @@",
                [
                    new DiffLine(DiffLineKind.Context, 1, 1, "same"),
                    new DiffLine(DiffLineKind.Removed, 2, null, "old"),
                    new DiffLine(DiffLineKind.Added, null, 2, added),
                ]),
        ]);
}
