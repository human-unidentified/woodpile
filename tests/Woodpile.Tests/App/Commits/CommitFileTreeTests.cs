using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class CommitFileTreeTests
{
    private static readonly CommitFileItem[] Files =
    [
        File("README.md"),
        File("src/App/Views/A.cs"),
        File("src/App/Views/B.cs"),
        File("src/a.cs"),
    ];

    [Fact]
    public void Tree_ShowsFoldersBeforeFilesAndNamesOnly()
    {
        var tree = Tree(Files);

        Assert.Equal(["0 src/", "1 src/App/Views/", "2 A.cs", "2 B.cs", "1 a.cs", "0 README.md"], Lines(tree));
        Assert.Equal("A.cs", tree.FirstFileRow!.Text);
        Assert.Equal("src/App/Views/A.cs", tree.FirstFileRow.Tooltip);
    }

    [Fact]
    public void List_KeepsTheOrderAndTheFullPaths()
    {
        var tree = Tree(Files, asTree: false);

        Assert.Equal(Files.Select(file => "0 " + file.Path), Lines(tree));
        Assert.StartsWith("README.md" + Environment.NewLine, tree.FirstFileRow!.Tooltip, StringComparison.Ordinal);
    }

    [Fact]
    public void Rename_ShowsTheOldPath()
    {
        var renamed = new CommitFileItem("src/new.cs", "old.cs", "R  src/new.cs", FileChangeStatus.Renamed);

        Assert.Equal(
            "src/new.cs" + Environment.NewLine + "Renamed from old.cs",
            Tree([renamed]).FirstFileRow!.Tooltip);
        Assert.Equal("old.cs -> src/new.cs", Tree([renamed], asTree: false).FirstFileRow!.Text);
    }

    [Fact]
    public void DeletedFileAndNewFolderWithOneName_HaveDifferentKeys()
    {
        var tree = Tree([File("a"), File("a/b.cs")]);

        Assert.Equal(["a/", "a/b.cs", "a"], tree.Rows.Cast<ITreeRow>().Select(row => row.Key));
    }

    [Fact]
    public void ClosedFolder_HidesItsRowsButGivesAllFiles()
    {
        var collapsed = new HashSet<string>();
        var tree = Tree(Files, collapsed: collapsed);
        var folder = Folder(tree, "src");

        tree.SetExpanded(folder, false);

        Assert.Equal(["0 src/", "0 README.md"], Lines(tree));
        Assert.Equal(["src/App/Views/A.cs", "src/App/Views/B.cs", "src/a.cs"], Paths(tree.FilesOf([folder])));
        Assert.Equal(["src"], collapsed);

        tree.SetExpanded(folder, true);

        Assert.Equal(6, tree.Rows.Count);
        Assert.Empty(collapsed);
    }

    [Fact]
    public void ClosedFolders_StayClosedInANewTreeOfTheSameCommit()
    {
        var tree = Tree(Files, collapsed: ["src/App/Views"]);

        Assert.Equal(["0 src/", "1 src/App/Views/", "1 a.cs", "0 README.md"], Lines(tree));
        Assert.Equal("src/a.cs", tree.FirstFileRow!.File.Path);
    }

    [Fact]
    public void SubfoldersChangeTogether()
    {
        var tree = Tree(Files);
        var folder = Folder(tree, "src");

        tree.SetExpanded(folder, false, withSubfolders: true);

        Assert.Equal((false, true), tree.Expansion(folder));

        tree.SetExpanded(folder, true);

        Assert.Equal(["0 src/", "1 src/App/Views/", "1 a.cs", "0 README.md"], Lines(tree));
        Assert.Equal((false, false), tree.Expansion(folder));

        tree.SetExpanded(folder, true, withSubfolders: true);

        Assert.Equal((true, false), tree.Expansion(folder));
        Assert.Equal(6, tree.Rows.Count);
    }

    [Fact]
    public void FilesOf_HasNoRepeatsAndUsesTheListOrder()
    {
        var tree = Tree(Files);
        var rows = tree.Rows.Cast<ITreeRow>().ToList();

        var files = tree.FilesOf([rows[5], rows[2], rows[1]]);

        Assert.Equal(["src/App/Views/A.cs", "src/App/Views/B.cs", "README.md"], Paths(files));
    }

    [Fact]
    public void VisibleSelection_PutsTheClosedFolderInPlaceOfHiddenRows()
    {
        var tree = Tree(Files);
        var rows = tree.Rows.Cast<ITreeRow>().ToList();
        ITreeRow[] selected = [rows[2], rows[5]];
        var folder = Folder(tree, "src");

        tree.SetExpanded(folder, false);

        Assert.Equal([folder, rows[5]], tree.VisibleSelection(selected, folder));
        Assert.Equal([rows[5]], tree.VisibleSelection([rows[5]], folder));
    }

    [Fact]
    public void RowsFor_OpensTheFoldersOfTheFiles()
    {
        var collapsed = new HashSet<string> { "src", "src/App/Views" };
        var tree = Tree(Files, collapsed: collapsed);

        var rows = tree.RowsFor([Files[1]]);

        Assert.Equal("A.cs", Assert.IsType<CommitFileRow>(Assert.Single(rows)).Text);
        Assert.Empty(collapsed);
        Assert.Equal(6, tree.Rows.Count);
    }

    [Fact]
    public void ParentOf_IsTheNearestFolderAbove()
    {
        var tree = Tree(Files);
        var rows = tree.Rows.Cast<ITreeRow>().ToList();

        Assert.Same(rows[1], tree.Rows.ParentOf(rows[3]));
        Assert.Same(rows[0], tree.Rows.ParentOf(rows[4]));
        Assert.Null(tree.Rows.ParentOf(rows[5]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToggleTooltip_SaysWhatAClickDoes(bool asTree) =>
        Assert.Equal(
            asTree ? "Show changed files as a flat list." : "Show changed files as folders.",
            FileTreeToggle.Tooltip(asTree));

    private static CommitFileItem File(string path) => new(path, null, "M  " + path, FileChangeStatus.Modified);

    private static CommitFileTree Tree(
        IReadOnlyList<CommitFileItem> files,
        bool asTree = true,
        HashSet<string>? collapsed = null) =>
        new(files, asTree, collapsed ?? []);

    private static FileFolderRow Folder(CommitFileTree tree, string key) =>
        tree.Rows.Cast<ITreeRow>().OfType<FileFolderRow>().Single(row => row.FolderKey == key);

    private static IEnumerable<string> Paths(IEnumerable<CommitFileItem> files) => files.Select(file => file.Path);

    private static IEnumerable<string> Lines(CommitFileTree tree) =>
        tree.Rows.Cast<ITreeRow>().Select(row =>
            $"{row.Depth} {(row is CommitFileRow file ? file.Text : row.Key)}");
}
