using Avalonia.Input;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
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

    [Fact]
    public async Task DetailMode_RepeatedClicksKeepActiveButtonChecked()
    {
        using var repo = TreeListRepo.Create(TreeKind.BrowseFiles);
        await app.RunAsync(async driver =>
        {
            await TreeListView.OpenAsync(driver, repo, TreeKind.BrowseFiles);
            var desktop = Assert.IsAssignableFrom<IClassicDesktopStyleApplicationLifetime>(
                Avalonia.Application.Current?.ApplicationLifetime);
            var browser = desktop.Windows.OfType<RepoBrowserWindow>().Single();
            var model = Assert.IsType<RepoBrowserViewModel>(browser.DataContext);
            var buttons = browser.GetVisualDescendants().OfType<ToggleButton>().ToArray();
            var contents = buttons.Single(button => Equals(button.Content, "Contents"));
            var history = buttons.Single(button => Equals(button.Content, "History"));
            WindowDriver.Click(contents);
            Assert.True(contents.IsChecked);
            Assert.Equal(BrowserDetailMode.Contents, model.DetailMode);
            WindowDriver.Click(history);
            WindowDriver.Click(history);
            Assert.True(history.IsChecked);
            Assert.False(contents.IsChecked);
            Assert.Equal(BrowserDetailMode.History, model.DetailMode);
        });
    }

    [Fact]
    public async Task RefPicker_MissingSelectionClosesWithWarning()
    {
        using var repo = TreeListRepo.Create(TreeKind.BrowseFiles);
        repo.Run("checkout", "-b", "without-file");
        repo.Run("rm", "-f", "--", "a/deep/x");
        repo.Commit("Remove file");
        repo.Run("checkout", "main");
        await app.RunAsync(async driver =>
        {
            await TreeListView.OpenAsync(driver, repo, TreeKind.BrowseFiles);
            var desktop = Assert.IsAssignableFrom<IClassicDesktopStyleApplicationLifetime>(
                Avalonia.Application.Current?.ApplicationLifetime);
            var browser = desktop.Windows.OfType<RepoBrowserWindow>().Single();
            var model = Assert.IsType<RepoBrowserViewModel>(browser.DataContext);
            await model.SelectPathAsync("a/deep/x");
            var button = browser.FindControl<Button>("RefPickerButton")!;
            WindowDriver.Click(button);
            var input = browser.FindControl<TextBox>("RefInput")!;
            await driver.WaitForAsync(() => input.IsFocused);
            input.Text = "refs/heads/without-file";
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.Reference == "refs/heads/without-file");
            await driver.WaitForAsync(() => button.Flyout?.IsOpen == false);
            Assert.True(model.HasBanner);
            Assert.Equal("a", model.SelectedPath);
        });
    }

    [Fact]
    public async Task Breadcrumb_SelectsAncestorAndRoot()
    {
        using var repo = TreeListRepo.Create(TreeKind.BrowseFiles);
        await app.RunAsync(async driver =>
        {
            var tree = await TreeListView.OpenAsync(driver, repo, TreeKind.BrowseFiles);
            await tree.OpenAllFoldersAsync();
            tree.Click("x");
            var desktop = Assert.IsAssignableFrom<IClassicDesktopStyleApplicationLifetime>(
                Avalonia.Application.Current?.ApplicationLifetime);
            var browser = desktop.Windows.OfType<RepoBrowserWindow>().Single();
            var vm = (RepoBrowserViewModel)browser.DataContext!;
            await driver.WaitForAsync(() => vm.SelectedRow?.Path == "a/deep/x");
            await driver.WaitForAsync(() => browser.GetVisualDescendants().OfType<Button>()
                .Any(button => button.DataContext is RepoBreadcrumb { Path: "a" }));
            var ancestor = browser.GetVisualDescendants().OfType<Button>()
                .Single(button => button.DataContext is RepoBreadcrumb { Path: "a" });
            WindowDriver.Click(ancestor);
            await driver.WaitForAsync(() => vm.SelectedRow?.Path == "a");
            var root = browser.GetVisualDescendants().OfType<Button>()
                .Single(button => button.DataContext is RepoBreadcrumb { Path.Length: 0 });
            WindowDriver.Click(root);
            await driver.WaitForAsync(() => vm.IsRootSelected);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingTabOrMainWindow_ClosesBrowser(bool closeMain)
    {
        using var repo = TreeListRepo.Create(TreeKind.BrowseFiles);
        await app.RunAsync(async driver =>
        {
            await TreeListView.OpenAsync(driver, repo, TreeKind.BrowseFiles);
            var desktop = Assert.IsAssignableFrom<IClassicDesktopStyleApplicationLifetime>(
                Avalonia.Application.Current?.ApplicationLifetime);
            var browser = desktop.Windows.OfType<RepoBrowserWindow>().Single();
            var closed = false;
            browser.Closed += (_, _) => closed = true;
            if (closeMain)
            {
                driver.Window.Close();
            }
            else
            {
                driver.Window.Activate();
                await driver.WaitForAsync(() => driver.Window.IsActive);
                driver.Press(PhysicalKey.W, WindowDriver.PlatformModifier);
            }

            await driver.ConfirmCloseAsync(driver.Window);
            await driver.WaitForAsync(() => closed);
        });
    }

    [Fact]
    public async Task RefPicker_ChangesRefAndActivatesExistingWindow()
    {
        using var repo = TreeListRepo.Create(TreeKind.BrowseFiles);
        await app.RunAsync(async driver =>
        {
            await TreeListView.OpenAsync(driver, repo, TreeKind.BrowseFiles);
            var desktop = Assert.IsAssignableFrom<IClassicDesktopStyleApplicationLifetime>(
                Avalonia.Application.Current?.ApplicationLifetime);
            var first = desktop.Windows.OfType<RepoBrowserWindow>().Single();
            var firstModel = Assert.IsType<RepoBrowserViewModel>(first.DataContext);
            Assert.Equal("refs/heads/main", firstModel.Reference);
            var button = first.FindControl<Button>("RefPickerButton")!;
            WindowDriver.Click(button);
            var input = first.FindControl<TextBox>("RefInput")!;
            await driver.WaitForAsync(() => input.IsFocused);
            var refs = first.FindControl<ListBox>("RefList")!;
            await driver.WaitForAsync(() => refs.Items.Cast<object>().Contains("refs/heads/a/one"));
            WindowDriver.Press(first, PhysicalKey.Escape);
            await driver.WaitForAsync(() => button.Flyout?.IsOpen == false);
            await driver.WaitForAsync(() => button.IsFocused);
            Assert.Equal("refs/heads/main", firstModel.Reference);
            WindowDriver.Click(button);
            await driver.WaitForAsync(() => input.IsFocused);
            input.Text = "refs/heads/a/one";
            WindowDriver.Press(first, PhysicalKey.Enter);
            await driver.WaitForAsync(() => firstModel.Reference == "refs/heads/a/one");

            driver.Window.Activate();
            await driver.WaitForAsync(() => driver.Window.IsActive);
            driver.Press(PhysicalKey.E, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            await driver.WaitForAsync(() => desktop.Windows.OfType<RepoBrowserWindow>().Count() == 2);
            var second = desktop.Windows.OfType<RepoBrowserWindow>().Single(window => window != first);
            var secondModel = Assert.IsType<RepoBrowserViewModel>(second.DataContext);
            await driver.WaitForAsync(() => secondModel.CommitSha.Length > 0);
            Assert.Equal("refs/heads/main", secondModel.Reference);
            await secondModel.SelectPathAsync("a/deep/x");
            Assert.Equal("a/deep/x", secondModel.SelectedRow?.Path);
            secondModel.DetailMode = BrowserDetailMode.History;
            WindowDriver.Click(second.FindControl<Button>("RefPickerButton")!);
            var secondInput = second.FindControl<TextBox>("RefInput")!;
            await driver.WaitForAsync(() => secondInput.IsFocused);
            secondInput.Text = "refs/heads/a/one";
            WindowDriver.Press(second, PhysicalKey.Enter);
            await driver.WaitForAsync(() => first.IsActive);
            await driver.WaitForAsync(() => firstModel.SelectedRow?.Path == "a/deep/x");
            await driver.WaitForAsync(() => firstModel.DetailMode == BrowserDetailMode.History);
            Assert.Equal("refs/heads/main", secondModel.Reference);
            Assert.Equal("a/deep/x", secondModel.SelectedRow?.Path);
            Assert.Equal(2, desktop.Windows.OfType<RepoBrowserWindow>().Count());
        });
    }

    [Fact]
    public async Task RefPicker_AmbiguousText_KeepsStateAndAllowsExplicitChoice()
    {
        using var repo = TreeListRepo.Create(TreeKind.BrowseFiles);
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var prefix = sha[..7];
        repo.Branch(prefix);
        await app.RunAsync(async driver =>
        {
            var tree = await TreeListView.OpenAsync(driver, repo, TreeKind.BrowseFiles);
            await tree.OpenAllFoldersAsync();
            tree.Click("x");
            var desktop = Assert.IsAssignableFrom<IClassicDesktopStyleApplicationLifetime>(
                Avalonia.Application.Current?.ApplicationLifetime);
            var browser = desktop.Windows.OfType<RepoBrowserWindow>().Single();
            var model = Assert.IsType<RepoBrowserViewModel>(browser.DataContext);
            await driver.WaitForAsync(() => model.SelectedRow?.Path == "a/deep/x");
            var mainSha = model.CommitSha;
            var rows = model.Rows.Cast<RepoTreeRow>().ToArray();
            var button = browser.FindControl<Button>("RefPickerButton")!;
            WindowDriver.Click(button);
            var input = browser.FindControl<TextBox>("RefInput")!;
            await driver.WaitForAsync(() => input.IsFocused);
            var refs = browser.FindControl<ListBox>("RefList")!;
            var branchRef = $"refs/heads/{prefix}";
            await driver.WaitForAsync(() => refs.Items.Cast<object>().Contains(branchRef));

            input.Text = prefix;
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.HasBanner);
            Assert.Contains("ambiguous", model.Banner, StringComparison.OrdinalIgnoreCase);
            Assert.True(button.Flyout?.IsOpen);
            Assert.Equal("refs/heads/main", model.Reference);
            Assert.Equal(mainSha, model.CommitSha);
            Assert.Equal("a/deep/x", model.SelectedRow?.Path);
            Assert.Equal(rows, model.Rows.Cast<RepoTreeRow>());
            Assert.Single(desktop.Windows.OfType<RepoBrowserWindow>());

            refs.SelectedItem = branchRef;
            refs.ScrollIntoView(branchRef);
            refs.UpdateLayout();
            var item = Assert.IsType<ListBoxItem>(refs.ContainerFromItem(branchRef));
            Assert.True(item.Focus());
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.Reference == branchRef);
            await driver.WaitForAsync(() => button.Flyout?.IsOpen == false);
            Assert.False(model.HasBanner);
            Assert.Equal("a/deep/x", model.SelectedRow?.Path);

            WindowDriver.Click(button);
            await driver.WaitForAsync(() => input.IsFocused);
            input.Text = sha;
            WindowDriver.Press(browser, PhysicalKey.Enter);
            await driver.WaitForAsync(() => model.Reference == sha);
            await driver.WaitForAsync(() => button.Flyout?.IsOpen == false);
            Assert.Equal(sha, model.CommitSha);
            Assert.Equal("a/deep/x", model.SelectedRow?.Path);
        });
    }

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
