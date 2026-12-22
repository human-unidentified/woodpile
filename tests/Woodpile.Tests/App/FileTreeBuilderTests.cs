using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class FileTreeBuilderTests
{
    private sealed record Change(string Path, string? OldPath = null);

    private static IReadOnlyList<FileTreeEntry<Change>> Build(
        string[] paths,
        Func<string, bool>? isExpanded = null,
        bool asTree = true) =>
        FileTreeBuilder.Build(paths.Select(p => new Change(p)).ToList(), c => c.Path, isExpanded ?? (_ => true), asTree);

    private static string[] Describe<T>(IEnumerable<FileTreeEntry<T>> entries) =>
        entries.Select(e => $"{new string(' ', e.Depth)}{e.Label}{(e.Kind == FileTreeEntryKind.Folder ? $"/ ({e.FileCount})" : "")}").ToArray();

    [Fact]
    public void Build_CompressesAChainOfSingleFolders()
    {
        var entries = Build(["src/App/Views/A.cs", "src/App/Views/B.cs"]);

        Assert.Equal(["src/App/Views/ (2)", " A.cs", " B.cs"], Describe(entries));
        Assert.Equal("src/App/Views", entries[0].FolderKey);
    }

    [Fact]
    public void Build_FolderBeforeFile_AndFolderWithFilesIsNotMerged()
    {
        var entries = Build(["src/a.cs", "src/App/Views/B.cs"]);

        Assert.Equal(["src/ (2)", " App/Views/ (1)", "  B.cs", " a.cs"], Describe(entries));
        Assert.Equal("src/App/Views", entries[1].FolderKey);
    }

    [Fact]
    public void Build_CollapsedChain_HidesFilesButKeepsCount()
    {
        var entries = Build(["src/App/Views/A.cs", "src/App/Views/B.cs", "z.cs"], k => k != "src/App/Views");

        Assert.Equal(["src/App/Views/ (2)", "z.cs"], Describe(entries));
        Assert.False(entries[0].IsExpanded);
        Assert.Equal(2, FileTreeBuilder.FilesUnder(entries, "src/App/Views").Count);
    }

    [Fact]
    public void Build_CollapsedParent_CountsFilesOfNestedFolders()
    {
        var entries = Build(["a/x.cs", "a/b/y.cs", "a/b/z.cs"], k => k != "a");

        Assert.Equal(["a/ (3)"], Describe(entries));
        Assert.Equal(["x.cs", "y.cs", "z.cs"], FileTreeBuilder.FilesUnder(entries, "a").Select(c => c.Path.Split('/')[^1]).Order());
    }

    [Fact]
    public void Build_RootFilesAreAtDepthZero()
    {
        var entries = Build(["b.txt", "A.txt"]);

        Assert.Equal(["A.txt", "b.txt"], Describe(entries));
        Assert.All(entries, e => Assert.Equal(0, e.Depth));
        Assert.All(entries, e => Assert.Null(e.FolderKey));
    }

    [Fact]
    public void Build_SortsIgnoringCaseThenWithCase()
    {
        var entries = Build(["Docs/a.md", "docs/b.md", "b.md", "B.md"]);

        Assert.Equal(["Docs/ (1)", " a.md", "docs/ (1)", " b.md", "B.md", "b.md"], Describe(entries));
    }

    [Fact]
    public void Build_SpacesAndCyrillicInPaths()
    {
        var entries = Build(["Мои документы/отчёт 1.txt", "Мои документы/план.txt"]);

        Assert.Equal(["Мои документы/ (2)", " отчёт 1.txt", " план.txt"], Describe(entries));
        Assert.Equal("Мои документы", entries[0].FolderKey);
    }

    [Fact]
    public void Build_UntrackedFolder_IsOneLeafWithTrailingSlash()
    {
        var entries = Build(["src/new/", "src/a.cs", "tools/"]);

        Assert.Equal(["src/ (2)", " a.cs", " new/", "tools/"], Describe(entries));
        Assert.Equal(FileTreeEntryKind.File, entries[2].Kind);
        Assert.Equal("src/new/", entries[2].Item!.Path);
        Assert.Equal(FileTreeEntryKind.File, entries[3].Kind);
    }

    [Fact]
    public void Build_Rename_SitsAtTheNewPath()
    {
        var items = new List<Change> { new("new/dir/f.cs", "old/dir/f.cs"), new("old/other.cs") };

        var entries = FileTreeBuilder.Build(items, c => c.Path, _ => true, true);

        Assert.Equal(["new/dir/ (1)", " f.cs", "old/ (1)", " other.cs"], Describe(entries));
        Assert.Equal("old/dir/f.cs", entries[1].Item!.OldPath);
    }

    [Fact]
    public void Build_UnknownExpandedKeys_AreIgnored()
    {
        var entries = Build(["a/b.cs"], k => k == "gone/folder" || k == "a");

        Assert.Equal(["a/ (1)", " b.cs"], Describe(entries));
    }

    [Fact]
    public void Build_Flat_RepeatsTheInputOrder()
    {
        var entries = Build(["z/b.cs", "a.cs", "z/a.cs"], asTree: false);

        Assert.Equal(["z/b.cs", "a.cs", "z/a.cs"], entries.Select(e => e.Label));
        Assert.All(entries, e =>
        {
            Assert.Equal(FileTreeEntryKind.File, e.Kind);
            Assert.Equal(0, e.Depth);
        });
    }

    [Fact]
    public void Build_EmptyInput_GivesNoEntries()
    {
        Assert.Empty(Build([]));
    }

    [Fact]
    public void ResolveSelection_FolderAndFileInsideIt_GiveFilesWithoutDuplicates()
    {
        var entries = Build(["a/x.cs", "a/y.cs", "b.cs"]);

        var result = FileTreeBuilder.ResolveSelection(new[] { entries[0], entries[1], entries[3] });

        Assert.Equal(["a/x.cs", "a/y.cs", "b.cs"], result.Select(c => c.Path));
    }

    [Fact]
    public void ResolveSelection_CollapsedFolder_ReturnsHiddenFiles()
    {
        var entries = Build(["a/b/x.cs", "a/y.cs"], k => false);

        var result = FileTreeBuilder.ResolveSelection(entries);

        Assert.Equal(["a/b/x.cs", "a/y.cs"], result.Select(c => c.Path));
    }

    [Fact]
    public void FilesUnder_UnknownKey_IsEmpty()
    {
        Assert.Empty(FileTreeBuilder.FilesUnder(Build(["a/b.cs"]), "nope"));
    }

    [Fact]
    public void Build_TenThousandPaths_KeepsEveryFile()
    {
        var paths = Enumerable.Range(0, 10_000)
            .Select(i => $"src/mod{i % 40}/sub{i % 7}/file{i}.cs")
            .ToArray();

        var entries = Build(paths);

        Assert.Equal(10_000, entries.Count(e => e.Kind == FileTreeEntryKind.File));
        Assert.Equal(10_000, FileTreeBuilder.ResolveSelection(entries.Where(e => e.Depth == 0)).Count);
    }
}
