using Woodpile.App.ViewModels;
using Woodpile.Git.Model;

namespace Woodpile.Tests.App;

public sealed class DiscardTargetsTests
{
    [Theory]
    [InlineData(2, "2 files changed after you looked at them: 1.txt, 2.txt. The diff now shows the new content.")]
    [InlineData(5, "5 files changed after you looked at them: 1.txt, 2.txt, 3.txt and 2 more. The diff now shows the new content.")]
    public void ChangedNotice_GivesTheCountAndTheFirstNames(int count, string expected) =>
        Assert.Equal(expected, DiscardQuestion.ChangedNotice([.. Enumerable.Range(1, count).Select(i => $"{i}.txt")]));

    [Theory]
    [InlineData(DiffWhitespace.IgnoreAll, 1, "detail\nChanges that the diff options hide are discarded too.")]
    [InlineData(DiffWhitespace.IgnoreAll, 0, "detail")]
    [InlineData(DiffWhitespace.Exact, 1, "detail")]
    public void WithHiddenChanges_AddsTheLineOnlyWhenEditsCanBeHidden(DiffWhitespace whitespace, int lost, string expected) =>
        Assert.Equal(expected, DiscardQuestion.WithHiddenChanges("detail", whitespace, lost));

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

        var selection = await DiscardTargets.ForSelectionAsync(
            items,
            folder => Task.FromResult<IReadOnlyList<string>>([folder + "a", folder + "b"]));

        Assert.Equal(["src/changed.cs", "src/gone.cs"], selection.Tracked);
        Assert.Equal(["src/new.cs", "src/folder/a", "src/folder/b"], selection.UntrackedFiles);
        Assert.Equal(["src/folder/"], selection.UntrackedFolders);
    }

    [Fact]
    public void ForUnstage_AddsTheOldPathOfARenameButNotOfACopy()
    {
        var paths = DiscardTargets.ForUnstage(
        [
            new FileChangeItem("core/a.cs", "lib/a.cs", 'R', IsStaged: true),
            new FileChangeItem("core/b.cs", "lib/b.cs", 'C', IsStaged: true),
        ]);

        Assert.Equal(["core/a.cs", "lib/a.cs", "core/b.cs"], paths);
    }

    [Fact]
    public async Task Question_CountsANewFolderAsAFolder()
    {
        List<FileChangeItem> items =
        [
            new("changed.cs", null, 'M', false),
            new("new.cs", null, '?', false),
            new("folder/", null, '?', false),
        ];
        var selection = await DiscardTargets.ForSelectionAsync(
            items,
            folder => Task.FromResult<IReadOnlyList<string>>([folder + "a", folder + "b"]));

        var question = DiscardQuestion.For(items, selection, "Recycle Bin")!;

        Assert.EndsWith("1 untracked file and 1 untracked folder are moved to the Recycle Bin.", question.Detail);
    }

    [Fact]
    public void Question_CountsOnlyTheUntrackedFilesThatStillExist()
    {
        List<FileChangeItem> items =
        [
            new("changed.cs", null, 'M', false),
            new("new.cs", null, '?', false),
            new("gone.cs", null, '?', false),
        ];
        var selection = new DiscardSelection(
            ["changed.cs"],
            ["new.cs", "gone.cs"],
            [],
            [],
            [],
            false);

        var question = DiscardQuestion.For(items, selection, "Recycle Bin", path => path == "new.cs")!;

        Assert.EndsWith("1 untracked file is moved to the Recycle Bin.", question.Detail);
    }

    [Fact]
    public void Question_NamesTheSurvivingNewFileWhenTheFirstOneIsGone()
    {
        List<FileChangeItem> items =
        [
            new("new1.txt", null, '?', false),
            new("new2.txt", null, '?', false),
        ];
        var selection = new DiscardSelection(
            [],
            ["new1.txt", "new2.txt"],
            [],
            [],
            [],
            false);

        var question = DiscardQuestion.For(items, selection, "Recycle Bin", path => path == "new2.txt")!;

        Assert.Equal("Delete file", question.Title);
        Assert.Equal("Delete 'new2.txt'?", question.Question);
    }

    [Fact]
    public void Question_ListsOnlyTheSurvivingNewFiles()
    {
        List<FileChangeItem> items =
        [
            new("new1.txt", null, '?', false),
            new("new2.txt", null, '?', false),
            new("new3.txt", null, '?', false),
        ];
        var selection = new DiscardSelection(
            [],
            ["new1.txt", "new2.txt", "new3.txt"],
            [],
            [],
            [],
            false);

        var question = DiscardQuestion.For(items, selection, "Recycle Bin", path => path != "new1.txt")!;

        Assert.Equal("Delete files", question.Title);
        Assert.Equal("Delete 2 files?", question.Question);
        Assert.Equal(["new2.txt", "new3.txt"], question.Items);
    }

    [Fact]
    public void Question_MixedSelectionListsOnlyTheSurvivingNewFiles()
    {
        List<FileChangeItem> items =
        [
            new("changed.cs", null, 'M', false),
            new("new1.txt", null, '?', false),
            new("new2.txt", null, '?', false),
            new("new3.txt", null, '?', false),
        ];
        var selection = new DiscardSelection(
            ["changed.cs"],
            ["new1.txt", "new2.txt", "new3.txt"],
            [],
            [],
            [],
            false);

        var question = DiscardQuestion.For(items, selection, "Recycle Bin", path => path != "new1.txt")!;

        Assert.Equal(["changed.cs", "new2.txt (untracked)", "new3.txt (untracked)"], question.Items);
        Assert.EndsWith("2 untracked files are moved to the Recycle Bin.", question.Detail);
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
