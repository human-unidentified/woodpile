using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class ChangeTreesTests
{
    [Fact]
    public void ToolFile_IsNoneForASelectedFolderAndTheFileForASelectedFileRow()
    {
        var trees = new ChangeTrees();
        trees.Update([], [new("src/a.cs", null, FileChangeStatus.Modified, false), new("src/b.cs", null, FileChangeStatus.Modified, false)], true, null);
        var folder = trees.Unstaged.Rows.Cast<ITreeRow>().OfType<FileFolderRow>().Single();

        trees.Select(false, [folder]);
        Assert.Null(trees.ToolFile(trees.SelectedFiles[0]));

        var row = trees.Unstaged.Rows.Cast<ITreeRow>().OfType<ChangeFileRow>().First();
        trees.Select(false, [folder, row]);
        Assert.Equal(row.File, trees.ToolFile(row.File));
    }

    [Fact]
    public void Select_AllRowsInAnyOrder_GivesEveryFileInListOrder()
    {
        var files = Files(10_000);
        var trees = Trees(unstaged: files, asTree: false);

        trees.Select(isStaged: false, Enumerable.Reverse(Rows(trees.Unstaged)).ToList());

        Assert.Equal(files, trees.SelectedFiles);
    }

    [Fact]
    public void Select_FarApartRows_GivesOnlyThoseFiles()
    {
        var files = Files(10_000);
        var trees = Trees(unstaged: files, asTree: false);

        trees.Select(false, new[] { 9_999, 4_001, 4_000, 4_002, 0 }.Select(i => Rows(trees.Unstaged)[i]).ToList());

        Assert.Equal([files[0], files[4_000], files[4_001], files[4_002], files[9_999]], trees.SelectedFiles);
    }

    [Fact]
    public void Select_Nothing_GivesNoFiles() => Assert.Empty(Trees(unstaged: Files(3)).SelectedFiles);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Select_Folder_GivesTheFilesOfItsListOnly(bool isStaged)
    {
        var trees = Trees(
            staged: [File("src/a.cs", true), File("src/both.cs", true)],
            unstaged: [File("src/both.cs"), File("src/c.cs"), File("src/deep/d.cs")]);
        var folder = Folder(trees.Tree(isStaged), "src");

        trees.Select(isStaged, [folder]);

        var expected = isStaged ? new[] { "src/a.cs", "src/both.cs" } : ["src/deep/d.cs", "src/both.cs", "src/c.cs"];
        Assert.Equal(expected, Paths(trees));
        Assert.All(trees.SelectedFiles, file => Assert.Equal(isStaged, file.IsStaged));
        Assert.Equal(expected.Length, folder.FileCount);
        Assert.Equal(isStaged, folder.IsStaged);
    }

    [Fact]
    public void Select_ClosedFolder_GivesTheFilesOfClosedSubfoldersToo()
    {
        var trees = Trees(unstaged: [File("src/a.cs"), File("src/deep/b.cs")]);
        trees.SetExpanded(Folder(trees.Unstaged, "src/deep"), expanded: false);
        trees.SetExpanded(Folder(trees.Unstaged, "src"), expanded: false);

        trees.Select(false, [Folder(trees.Unstaged, "src")]);

        Assert.Equal(["src/deep/b.cs", "src/a.cs"], Paths(trees));
    }

    [Fact]
    public void Select_FolderAndAFileInside_GivesEachFileOnce()
    {
        var trees = Trees(unstaged: [File("src/a.cs"), File("src/b.cs")]);

        trees.Select(false, Rows(trees.Unstaged));

        Assert.Equal(["src/a.cs", "src/b.cs"], Paths(trees));
    }

    [Fact]
    public void CloseFolder_WithASelectedFile_SelectsTheFolder()
    {
        var trees = Trees(unstaged: [File("src/a.cs"), File("src/b.cs"), File("top.cs")]);
        trees.Select(false, [FileRow(trees.Unstaged, "src/a.cs"), FileRow(trees.Unstaged, "top.cs")]);

        trees.SetExpanded(Folder(trees.Unstaged, "src"), expanded: false);

        Assert.Equal(["src/", "top.cs"], trees.SelectedRows.Select(row => row.Key));
        Assert.Equal(["src/a.cs", "src/b.cs", "top.cs"], Paths(trees));
    }

    [Fact]
    public void CloseFolder_InTheOtherList_KeepsTheSelection()
    {
        var trees = Trees(staged: [File("src/a.cs", true)], unstaged: [File("src/b.cs")]);
        trees.Select(false, [FileRow(trees.Unstaged, "src/b.cs")]);

        trees.SetExpanded(Folder(trees.Staged, "src"), expanded: false);

        Assert.Equal(["src/b.cs"], Paths(trees));
        Assert.False(trees.IsStagedSelected);
    }

    [Fact]
    public void Update_SameFiles_KeepsTheRows()
    {
        var trees = Trees(staged: [File("x/a", true)], unstaged: [File("x/b")]);
        var (staged, unstaged) = (trees.Staged, trees.Unstaged);

        var changed = trees.Update([File("x/a", true)], [File("x/b")], asTree: true, primaryPath: null);

        Assert.Equal((false, false), changed);
        Assert.Same(staged, trees.Staged);
        Assert.Same(unstaged, trees.Unstaged);
    }

    [Fact]
    public void Update_OneListChanged_KeepsTheRowsOfTheOther()
    {
        var trees = Trees(staged: [File("x/a", true)], unstaged: [File("x/b")]);
        var staged = trees.Staged;

        var changed = trees.Update([File("x/a", true)], [File("x/b"), File("x/c")], asTree: true, primaryPath: null);

        Assert.Equal((false, true), changed);
        Assert.Same(staged, trees.Staged);
    }

    [Fact]
    public void Update_KeepsThePathsThatAreStillThereAndAddsNoOther()
    {
        var old = Files(10);
        var fresh = Files(12).Where(item => item.Path != old[5].Path).ToList();
        var trees = Trees(unstaged: old);
        trees.Select(false, new[] { 2, 5, 9 }.Select(i => Rows(trees.Unstaged)[i]).ToList());

        trees.Update([], fresh, asTree: true, primaryPath: old[5].Path);

        Assert.Equal([old[2].Path, old[9].Path], Paths(trees));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Update_PartlyStagedFiles_StaysInTheSameList(bool isStaged)
    {
        var staged = Files(3, staged: true);
        var unstaged = Files(3);
        var trees = Trees(staged, unstaged);
        trees.Select(isStaged, [Rows(trees.Tree(isStaged))[0], Rows(trees.Tree(isStaged))[1]]);

        trees.Update([.. staged, File("z", true)], [.. unstaged, File("z")], asTree: true, primaryPath: staged[0].Path);

        Assert.Equal(isStaged, trees.IsStagedSelected);
        Assert.Equal([staged[0].Path, staged[1].Path], Paths(trees));
    }

    [Fact]
    public void Update_FilesThatMovedToTheOtherList_AreNotSelectedWithoutAPrimaryFile()
    {
        var trees = Trees(unstaged: Files(3));
        trees.Select(false, Rows(trees.Unstaged));

        trees.Update(Files(3, staged: true), [], asTree: true, primaryPath: null);

        Assert.Empty(trees.SelectedFiles);
    }

    [Fact]
    public void Update_SelectedFileThatMoved_IsFollowedToTheOtherList()
    {
        var trees = Trees(unstaged: [File("src/a.cs"), File("src/b.cs")]);
        trees.Select(false, [FileRow(trees.Unstaged, "src/a.cs")]);

        trees.Update([File("src/a.cs", true), File("src/other.cs", true)], [File("src/b.cs")], asTree: true, "src/a.cs");

        Assert.True(trees.IsStagedSelected);
        Assert.Equal(["src/a.cs"], Paths(trees));
    }

    [Fact]
    public void Update_SelectedFolderThatMoved_IsNotFollowed()
    {
        var trees = Trees(staged: [File("src/old.cs", true)], unstaged: [File("src/a.cs")]);
        trees.Select(false, [Folder(trees.Unstaged, "src")]);

        trees.Update([File("src/a.cs", true), File("src/old.cs", true)], [], asTree: true, "src/a.cs");

        Assert.Empty(trees.SelectedRows);
        Assert.Empty(trees.SelectedFiles);
    }

    [Fact]
    public void Update_SelectedFolderWithANewFile_GivesTheNewFileToo()
    {
        var trees = Trees(unstaged: [File("src/a.cs")]);
        trees.Select(false, [Folder(trees.Unstaged, "src")]);

        trees.Update([], [File("src/a.cs"), File("src/b.cs")], asTree: true, "src/a.cs");

        Assert.Equal(["src/"], trees.SelectedRows.Select(row => row.Key));
        Assert.Equal(["src/a.cs", "src/b.cs"], Paths(trees));
        Assert.Equal(2, Folder(trees.Unstaged, "src").FileCount);
    }

    [Fact]
    public void Update_UsesThePathAndIgnoresTheStatus()
    {
        var files = Files(5);
        var trees = Trees(unstaged: files);
        trees.Select(false, [Rows(trees.Unstaged)[3], Rows(trees.Unstaged)[1]]);

        trees.Update([], files.Select(file => file with { Status = FileChangeStatus.Modified }).ToList(), asTree: true, primaryPath: null);

        Assert.Equal([files[1].Path, files[3].Path], Paths(trees));
    }

    [Fact]
    public void Update_ClosedFoldersStayClosedPerList()
    {
        var trees = Trees(staged: [File("src/a.cs", true)], unstaged: [File("src/b.cs")]);
        trees.SetExpanded(Folder(trees.Unstaged, "src"), expanded: false);

        trees.Update([File("src/a.cs", true), File("src/c.cs", true)], [File("src/b.cs"), File("src/d.cs")], true, null);

        Assert.False(Folder(trees.Unstaged, "src").IsExpanded);
        Assert.True(Folder(trees.Staged, "src").IsExpanded);
        Assert.Single(Rows(trees.Unstaged));
    }

    [Fact]
    public void Update_DeletedFileAndFolderWithOneName_AreNotMixed()
    {
        var trees = Trees(unstaged: [File("a"), File("a/b.cs")]);
        trees.Select(false, [FileRow(trees.Unstaged, "a")]);

        trees.Update([], [File("a"), File("a/b.cs"), File("c")], asTree: true, primaryPath: "a");

        Assert.Equal(["a"], Paths(trees));
    }

    [Fact]
    public void SwitchToList_WithASelectedFolder_SelectsItsFiles()
    {
        var files = new[] { File("src/a.cs"), File("src/b.cs"), File("top.cs") };
        var trees = Trees(unstaged: files);
        trees.SetExpanded(Folder(trees.Unstaged, "src"), expanded: false);
        trees.Select(false, [Folder(trees.Unstaged, "src")]);

        trees.Update([], files, asTree: false, primaryPath: "src/a.cs");

        Assert.Equal(["src/a.cs", "src/b.cs"], trees.SelectedRows.Select(row => row.Key));
    }

    [Fact]
    public void SwitchToTree_OpensTheFolderOfASelectedFile()
    {
        var files = new[] { File("src/a.cs"), File("src/b.cs") };
        var trees = Trees(unstaged: files);
        trees.SetExpanded(Folder(trees.Unstaged, "src"), expanded: false);
        trees.Update([], files, asTree: false, primaryPath: null);
        trees.Select(false, [Rows(trees.Unstaged)[0]]);

        trees.Update([], files, asTree: true, primaryPath: "src/a.cs");

        Assert.True(Folder(trees.Unstaged, "src").IsExpanded);
        Assert.Equal(["src/a.cs"], trees.SelectedRows.Select(row => row.Key));
    }

    [Fact]
    public void UntrackedFolder_IsOneFileRow()
    {
        var trees = Trees(unstaged: [File("src/a.cs"), File("src/new/")]);

        var row = FileRow(trees.Unstaged, "src/new/");

        Assert.Equal("new/", row.Text);
        Assert.Equal(1, row.Depth);
    }

    [Fact]
    public void List_ShowsTheRenameAsBefore()
    {
        var trees = Trees(staged: [new FileChangeItem("b/new.cs", "a/old.cs", FileChangeStatus.Renamed, true)], asTree: false);

        var row = FileRow(trees.Staged, "b/new.cs");

        Assert.Equal("a/old.cs -> b/new.cs", row.Text);
        Assert.Equal("a/old.cs -> b/new.cs\nDouble-click to open in editor", row.Tooltip);
    }

    private static List<FileChangeItem> Files(int count, bool staged = false) =>
        Enumerable.Range(0, count).Select(i => File($"file-{i:D5}.txt", staged)).ToList();

    private static FileChangeItem File(string path, bool staged = false) => new(path, null, FileChangeStatus.Untracked, staged);

    private static ChangeTrees Trees(
        IReadOnlyList<FileChangeItem>? staged = null,
        IReadOnlyList<FileChangeItem>? unstaged = null,
        bool asTree = true)
    {
        var trees = new ChangeTrees(asTree);
        trees.Update(staged ?? [], unstaged ?? [], asTree, primaryPath: null);
        return trees;
    }

    private static List<ITreeRow> Rows(ChangeFileTree tree) => tree.Rows.Cast<ITreeRow>().ToList();

    private static FileFolderRow Folder(ChangeFileTree tree, string key) =>
        Rows(tree).OfType<FileFolderRow>().Single(row => row.FolderKey == key);

    private static ChangeFileRow FileRow(ChangeFileTree tree, string path) =>
        Rows(tree).OfType<ChangeFileRow>().Single(row => row.File.Path == path);

    private static IEnumerable<string> Paths(ChangeTrees trees) => trees.SelectedFiles.Select(file => file.Path);
}
