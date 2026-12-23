using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class DiscardTargetsTests
{
    [Fact]
    public async Task ForSelection_SplitsTrackedNewFilesAndNewFolders()
    {
        List<FileChangeItem> items =
        [
            new("src/changed.cs", null, 'M', false),
            new("src/gone.cs", null, 'D', false),
            new("src/new.cs", null, '?', false),
            new("src/folder/", null, '?', false),
        ];

        var (tracked, files, folders) = await DiscardTargets.ForSelectionAsync(
            items,
            folder => Task.FromResult<IReadOnlyList<string>>([folder + "a", folder + "b"]));

        Assert.Equal(["src/changed.cs", "src/gone.cs"], tracked);
        Assert.Equal(["src/new.cs", "src/folder/a", "src/folder/b"], files);
        Assert.Equal(["src/folder/"], folders);
    }

    [Fact]
    public void ForAll_SkipsUntrackedAndAddsBothSidesOfRename()
    {
        var paths = DiscardTargets.ForAll(
        [
            new FileChangeItem("new.txt", "old.txt", 'R', IsStaged: true),
            new FileChangeItem("new.txt", null, 'M', IsStaged: false),
            new FileChangeItem("untracked.txt", null, '?', IsStaged: false),
        ]);

        Assert.Equal(["new.txt", "old.txt"], paths);
    }
}
