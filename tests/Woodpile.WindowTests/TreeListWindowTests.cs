using Avalonia.Input;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

/// <summary>The keys and the clicks that the tree lists of the app have in common.</summary>
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class TreeListWindowTests(HeadlessApp app)
{
    private const string AllOpen = "v a\n  v deep\n    x\n  one\n  two\nmain";
    private const string DeepClosed = "v a\n  > deep\n  one\n  two\nmain";
    private const string AllClosed = "> a\nmain";

    public static TheoryData<TreeKind> AllTrees => new(Enum.GetValues<TreeKind>());

    // One start of the app for each list, because a start takes most of the time.
    // Each check starts and ends with all folders open.
    [Theory]
    [MemberData(nameof(AllTrees))]
    public async Task KeysAndClicks_WorkTheSameInAllTrees(TreeKind kind)
    {
        using var repo = TreeListRepo.Create(kind);
        await app.RunAsync(async driver =>
        {
            var tree = await TreeListView.OpenAsync(driver, repo, kind);
            await tree.OpenAllFoldersAsync();

            await LeftAndRight_OpenAndCloseAFolder_AndMoveInTheTree(tree);
            await ShiftLeft_DoesNotCloseAFolder(tree);
            await Enter_OpensAndClosesAFolder(tree);
            await DoubleClick_OpensAndClosesAFolder(tree);
            await Chevron_TogglesOnceForEachClick_AndKeepsTheSelection(tree);
            if (kind != TreeKind.BrowseFiles)
            {
                await ExpandAllAndCollapseAll_ChangeTheFolderAndTheFoldersInside(tree);
            }

            if (kind == TreeKind.Branches)
            {
                await SpaceOnABranchFolder_OpensAndClosesIt(tree);
            }

            // The last check, because it empties the folder.
            if (kind is TreeKind.Unstaged or TreeKind.Staged)
            {
                await SpaceOnAFolderOfChanges_MovesItsFilesToTheOtherList(tree);
            }
        });
    }

    [Theory]
    [MemberData(nameof(AllTrees))]
    public async Task FolderWithManyRows_CreatesOnlyTheRowsInView(TreeKind kind)
    {
        const int Rows = 5000;
        using var repo = TreeListRepo.CreateBig(kind, Rows);
        await app.RunAsync(async driver =>
        {
            var tree = await TreeListView.OpenAsync(driver, repo, kind);
            await tree.OpenAllFoldersAsync();

            await driver.WaitForAsync(() => tree.Count > Rows, () => $"{tree.Count} rows");
            Assert.InRange(tree.CreatedRows, 1, 100);
        });
    }

    private static async Task LeftAndRight_OpenAndCloseAFolder_AndMoveInTheTree(TreeListView tree)
    {
        tree.Click("a");
        await tree.WaitForAsync(AllOpen, "a");

        Assert.True(tree.PressIsHandled(PhysicalKey.ArrowLeft), "The list did not handle Left on an open folder.");
        await tree.WaitForAsync(AllClosed, "a");
        tree.Press(PhysicalKey.ArrowRight);
        await tree.WaitForAsync(AllOpen, "a");
        tree.Press(PhysicalKey.ArrowRight);
        await tree.WaitForAsync(AllOpen, "deep");
        tree.Press(PhysicalKey.ArrowLeft);
        await tree.WaitForAsync(DeepClosed, "deep");
        tree.Press(PhysicalKey.ArrowLeft);
        await tree.WaitForAsync(DeepClosed, "a");

        tree.Click("one");
        tree.Press(PhysicalKey.ArrowRight);
        await tree.WaitForAsync(DeepClosed, "one");
        tree.Press(PhysicalKey.ArrowLeft);
        await tree.WaitForAsync(DeepClosed, "a");

        tree.Click("main");
        tree.Press(PhysicalKey.ArrowLeft);
        await tree.WaitForAsync(DeepClosed, "main");

        await tree.OpenAllFoldersAsync();
    }

    private static async Task ShiftLeft_DoesNotCloseAFolder(TreeListView tree)
    {
        tree.Click("a");

        Assert.False(tree.PressIsHandled(PhysicalKey.ArrowLeft, RawInputModifiers.Shift), "The list handled Shift+Left.");
        await tree.WaitForAsync(AllOpen, "a");
    }

    private static async Task Enter_OpensAndClosesAFolder(TreeListView tree)
    {
        tree.Click("a");

        tree.Press(PhysicalKey.Enter);
        await tree.WaitForAsync(AllClosed, "a");
        tree.Press(PhysicalKey.Enter);
        await tree.WaitForAsync(AllOpen, "a");
    }

    private static async Task DoubleClick_OpensAndClosesAFolder(TreeListView tree)
    {
        tree.Click("a", times: 2);
        await tree.WaitForAsync(AllClosed, "a");
        tree.Click("a", times: 2);
        await tree.WaitForAsync(AllOpen, "a");
    }

    private static async Task Chevron_TogglesOnceForEachClick_AndKeepsTheSelection(TreeListView tree)
    {
        tree.Click("main");
        Assert.Equal("IconChevronDown", tree.VisibleChevronIcon("a"));

        // A double-click on the chevron is two toggles and not a third one.
        tree.ClickChevron("a", times: 2);
        await tree.WaitForAsync(AllOpen, selected: "main", focused: "a");

        tree.ClickChevron("a");
        await tree.WaitForAsync(AllClosed, selected: "main", focused: "a");
        Assert.Equal("IconChevronRight", tree.VisibleChevronIcon("a"));

        tree.ClickChevron("a");
        await tree.WaitForAsync(AllOpen, selected: "main", focused: "a");
        Assert.Equal("IconChevronDown", tree.VisibleChevronIcon("a"));
    }

    private static async Task ExpandAllAndCollapseAll_ChangeTheFolderAndTheFoldersInside(TreeListView tree)
    {
        tree.Click("a", MouseButton.Right);
        await tree.ClickMenuItemAsync("Collapse all");
        await tree.WaitForAsync(AllClosed, "a");
        tree.Press(PhysicalKey.ArrowRight);
        await tree.WaitForAsync(DeepClosed, "a");

        tree.Click("a", MouseButton.Right);
        await tree.ClickMenuItemAsync("Expand all");
        await tree.WaitForAsync(AllOpen, "a");
    }

    private static async Task SpaceOnABranchFolder_OpensAndClosesIt(TreeListView tree)
    {
        tree.Click("a");

        tree.Press(PhysicalKey.Space);
        await tree.WaitForAsync(AllClosed, "a");
        tree.Press(PhysicalKey.Space);
        await tree.WaitForAsync(AllOpen, "a");
    }

    private static async Task SpaceOnAFolderOfChanges_MovesItsFilesToTheOtherList(TreeListView tree)
    {
        tree.Click("a");

        tree.Press(PhysicalKey.Space);
        await tree.WaitForAsync("main", "main");
    }
}
