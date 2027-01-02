using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Woodpile.App;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Blame;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DefaultMenuItemWindowTests(HeadlessApp app)
{
    private const string DefaultActionClass = "defaultAction";

    [Fact]
    public async Task LocalBranch_CheckoutIsBold()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        repo.Branch("side");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            driver.ViewModel.SidebarBranchesExpanded = true;
            await driver.WaitForAsync(() => BranchRow(driver, "side") is { Bounds.Width: > 0 });
            BranchRow(driver, "side")!.RaiseEvent(new ContextRequestedEventArgs());

            var checkout = await WaitForMenuItemAsync(driver, driver.Window, "Checkout");

            Assert.True(checkout.IsEnabled);
            Assert.Contains(DefaultActionClass, checkout.Classes);
            Assert.Equal(FontWeight.SemiBold, checkout.FontWeight);
            Assert.Same(checkout, Assert.Single(BoldItems(driver.Window)));
            await CloseMenuAsync(driver, driver.Window, "Checkout");
        });
    }

    [Fact]
    public async Task BranchOfAnotherWorktree_OffersOpenWorktreeInsteadOfCheckout()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        var linked = repo.RepoPath + "-linked";
        repo.Run("worktree", "add", "--quiet", linked, "-b", "side");
        try
        {
            await app.RunAsync(async driver =>
            {
                await driver.OpenAsync(repo, commits: 1);
                driver.ViewModel.SidebarBranchesExpanded = true;
                await driver.WaitForAsync(() => BranchRow(driver, "side") is { Bounds.Width: > 0, DataContext: BranchItem { IsInWorktree: true } });
                BranchRow(driver, "side")!.RaiseEvent(new ContextRequestedEventArgs());

                var open = await WaitForMenuItemAsync(driver, driver.Window, "Open worktree");
                var checkout = await WaitForMenuItemAsync(driver, driver.Window, "Checkout");
                var delete = await WaitForMenuItemAsync(driver, driver.Window, "Delete…");

                Assert.False(checkout.IsEnabled);
                Assert.False(delete.IsEnabled);
                Assert.Same(open, Assert.Single(BoldItems(driver.Window)));
                await CloseMenuAsync(driver, driver.Window, "Checkout");

                BranchRow(driver, "side")!.FindAncestorOfType<ListBoxItem>()!.Focus(NavigationMethod.Directional);
                WindowDriver.Press(driver.Window, PhysicalKey.Enter);

                await driver.WaitForAsync(() => Path.GetFileName(driver.Tab.RepoPath) == Path.GetFileName(linked));
            });
        }
        finally
        {
            TestDirectory.Delete(linked);
        }
    }

    [Fact]
    public async Task CurrentBranch_HasNoBoldItem()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            driver.ViewModel.SidebarBranchesExpanded = true;
            await driver.WaitForAsync(() => BranchRow(driver, "main") is { Bounds.Width: > 0 });
            BranchRow(driver, "main")!.RaiseEvent(new ContextRequestedEventArgs());

            var checkout = await WaitForMenuItemAsync(driver, driver.Window, "Checkout");

            Assert.False(checkout.IsEnabled);
            Assert.DoesNotContain(DefaultActionClass, checkout.Classes);
            Assert.Empty(BoldItems(driver.Window));
            await CloseMenuAsync(driver, driver.Window, "Checkout");
        });
    }

    [Fact]
    public async Task RemoteBranch_CheckoutIsBold()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("update-ref", "refs/remotes/origin/main", head);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            driver.ViewModel.SidebarRemotesExpanded = true;
            await driver.WaitForAsync(() => RemoteRow(driver, "origin/main") is { Bounds.Width: > 0 });
            RemoteRow(driver, "origin/main")!.RaiseEvent(new ContextRequestedEventArgs());

            var checkout = await WaitForMenuItemAsync(driver, driver.Window, "Checkout as local branch…");

            Assert.True(checkout.IsEnabled);
            Assert.Contains(DefaultActionClass, checkout.Classes);
            Assert.Same(checkout, Assert.Single(BoldItems(driver.Window)));
            await CloseMenuAsync(driver, driver.Window, "Checkout as local branch…");
        });
    }

    [Fact]
    public async Task Submodule_OpenIsBold()
    {
        using var child = HistoryRepo.Create(1);
        using var repo = HistoryRepo.Create(1);
        repo.Run("submodule", "--quiet", "add", child.RepoPath, "libs/child");
        repo.Commit("Add the submodule");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            driver.ViewModel.SidebarSubmodulesExpanded = true;
            await driver.WaitForAsync(() => tab.WorktreeList.Submodules.Count == 1);
            var submodule = tab.WorktreeList.Submodules[0];
            await driver.WaitForAsync(() => SubmoduleButton(driver, submodule) is { Bounds.Width: > 0 });
            SubmoduleButton(driver, submodule)!.RaiseEvent(new ContextRequestedEventArgs());

            var open = await WaitForMenuItemAsync(driver, driver.Window, "Open");

            Assert.True(open.IsEnabled);
            Assert.Contains(DefaultActionClass, open.Classes);
            Assert.Same(open, Assert.Single(BoldItems(driver.Window)));
            await CloseMenuAsync(driver, driver.Window, "Open");
        });
    }

    [Fact]
    public async Task CommitFileAndChangedFile_EditorIsBold()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var editorHeader = PlatformText.OpenInEditor(driver.ViewModel.EditorCommand);
            await SelectCommitFileAsync(driver, tab, "a.txt");
            driver.Find<ListBox>("CommitFilesList").RaiseEvent(new ContextRequestedEventArgs());

            var editor = await WaitForMenuItemAsync(driver, driver.Window, editorHeader);

            Assert.True(editor.IsEnabled);
            Assert.Contains(DefaultActionClass, editor.Classes);
            Assert.Same(editor, Assert.Single(BoldItems(driver.Window)));
            await CloseMenuAsync(driver, driver.Window, editorHeader);

            repo.WriteFile("a.txt", "working\n");
            await tab.RefreshStatusAsync();
            tab.ShowWorkspace(changes: true);
            var list = driver.Find<ListBox>("UnstagedChangesList");
            await SelectChangeFileAsync(driver, tab, list, "a.txt");
            list.RaiseEvent(new ContextRequestedEventArgs());

            editor = await WaitForMenuItemAsync(driver, driver.Window, editorHeader);

            Assert.True(editor.IsEnabled);
            Assert.Contains(DefaultActionClass, editor.Classes);
            Assert.Same(editor, Assert.Single(BoldItems(driver.Window)));
            await CloseMenuAsync(driver, driver.Window, editorHeader);
        });
    }

    [Fact]
    public async Task DeletedFile_HasNoBoldItem()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("gone.txt", "gone\n");
        repo.Commit("First");
        repo.WriteFile("a.txt", "two\n");
        File.Delete(Path.Combine(repo.RepoPath, "gone.txt"));
        repo.Commit("Second");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var editorHeader = PlatformText.OpenInEditor(driver.ViewModel.EditorCommand);
            await SelectCommitAsync(driver, "Second");
            await SelectCommitFileAsync(driver, tab, "gone.txt");
            driver.Find<ListBox>("CommitFilesList").RaiseEvent(new ContextRequestedEventArgs());

            var editor = await WaitForMenuItemAsync(driver, driver.Window, editorHeader);

            Assert.False(editor.IsEnabled);
            Assert.DoesNotContain(DefaultActionClass, editor.Classes);
            Assert.Empty(BoldItems(driver.Window));
            await CloseMenuAsync(driver, driver.Window, editorHeader);

            File.Delete(Path.Combine(repo.RepoPath, "a.txt"));
            await tab.RefreshStatusAsync();
            tab.ShowWorkspace(changes: true);
            var list = driver.Find<ListBox>("UnstagedChangesList");
            await SelectChangeFileAsync(driver, tab, list, "a.txt");
            list.RaiseEvent(new ContextRequestedEventArgs());

            editor = await WaitForMenuItemAsync(driver, driver.Window, editorHeader);

            Assert.False(editor.IsEnabled);
            Assert.DoesNotContain(DefaultActionClass, editor.Classes);
            Assert.Empty(BoldItems(driver.Window));
            await CloseMenuAsync(driver, driver.Window, editorHeader);
        });
    }

    [Fact]
    public async Task BranchCompareCommit_OpenInHistoryIsBold()
    {
        using var repo = new TempRepo();
        repo.WriteFile("base.txt", "base\n");
        repo.Commit("Base");
        repo.Run("switch", "--quiet", "-c", "feature");
        repo.WriteFile("feature.txt", "feature\n");
        repo.Commit("Feature");
        repo.Run("switch", "--quiet", "main");
        repo.WriteFile("main.txt", "main\n");
        repo.Commit("Main");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var flow = driver.ViewModel.BranchCompare.CompareLocalBranchAsync(tab, "feature");
            var dialog = await driver.WaitForDialogAsync<BranchCompareDialog>();
            var view = dialog.GetVisualDescendants().OfType<BranchCompareView>().Single();
            var viewModel = Assert.IsType<BranchCompareViewModel>(view.DataContext);
            await driver.WaitForAsync(() =>
                !viewModel.IsLoading && viewModel.CurrentCommits.Count > 0 && viewModel.SelectedCommits.Count > 0);
            var list = view.FindControl<ListBox>("CurrentCommitsList")!;
            await driver.WaitForAsync(() => list.GetRealizedContainers().OfType<ListBoxItem>()
                .Any(container => container.DataContext is BranchCompareCommitItem && container.Bounds.Width > 0));
            var row = list.GetRealizedContainers().OfType<ListBoxItem>()
                .First(container => container.DataContext is BranchCompareCommitItem);
            row.RaiseEvent(new ContextRequestedEventArgs());

            var item = await WaitForMenuItemAsync(driver, dialog, "Open in History");

            Assert.True(item.IsEnabled);
            Assert.Contains(DefaultActionClass, item.Classes);
            Assert.Same(item, Assert.Single(BoldItems(dialog)));
            await CloseMenuAsync(driver, dialog, "Open in History");
            WindowDriver.Press(dialog, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await flow;
        });
    }

    [Fact]
    public async Task BlameLine_ShowInHistoryIsBold_ForACommittedLineOnly()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "committed\n");
        repo.Commit("First");
        repo.WriteFile("a.txt", "committed\nuncommitted\n");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            await tab.OpenBlameAsync(new BlameTarget("a.txt"));
            await driver.WaitForAsync(() => tab.IsBlameView && tab.Blame.IsReady && tab.Blame.Lines?.Count == 2);
            var page = driver.Find<BlameView>("BlameHost");
            var control = page.FindControl<BlameViewControl>("BlameControl")!;

            tab.Blame.CurrentLine = 1;
            await driver.WaitForAsync(() => control.CurrentLine == 1 && tab.Blame.CurrentCommit is { IsUncommitted: false });
            control.RaiseEvent(new ContextRequestedEventArgs());
            var item = await WaitForMenuItemAsync(driver, driver.Window, "Show in History");

            Assert.True(item.IsEnabled);
            Assert.Contains(DefaultActionClass, item.Classes);
            Assert.Same(item, Assert.Single(BoldItems(driver.Window)));
            await CloseMenuAsync(driver, driver.Window, "Show in History");

            tab.Blame.CurrentLine = 2;
            await driver.WaitForAsync(() => control.CurrentLine == 2 && tab.Blame.CurrentCommit is { IsUncommitted: true });
            control.RaiseEvent(new ContextRequestedEventArgs());
            item = await WaitForMenuItemAsync(driver, driver.Window, "Show in History");

            Assert.False(item.IsEnabled);
            Assert.DoesNotContain(DefaultActionClass, item.Classes);
            Assert.Empty(BoldItems(driver.Window));
            await CloseMenuAsync(driver, driver.Window, "Show in History");
        });
    }

    [Fact]
    public async Task FolderTagAndStash_HaveNoBoldItem()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        repo.Branch("feature/one");
        repo.Run("tag", "v1.0");
        repo.WriteFile("a.txt", "two\n");
        repo.Run("stash", "push", "--quiet", "-m", "Work");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.ViewModel.SidebarBranchesExpanded = true;
            driver.ViewModel.SidebarTagsExpanded = true;
            driver.ViewModel.SidebarStashExpanded = true;
            await driver.WaitForAsync(() =>
                FolderRow(driver, "feature") is { Bounds.Width: > 0 }
                && TagRow(driver, "v1.0") is { Bounds.Width: > 0 }
                && StashRow(driver, tab) is { Bounds.Width: > 0 });

            FolderRow(driver, "feature")!.RaiseEvent(new ContextRequestedEventArgs());
            await WaitForMenuItemAsync(driver, driver.Window, "Expand all");
            Assert.Empty(BoldItems(driver.Window));
            await CloseMenuAsync(driver, driver.Window, "Expand all");

            TagRow(driver, "v1.0")!.RaiseEvent(new ContextRequestedEventArgs());
            await WaitForMenuItemAsync(driver, driver.Window, "Checkout (detached HEAD)…");
            Assert.Empty(BoldItems(driver.Window));
            await CloseMenuAsync(driver, driver.Window, "Checkout (detached HEAD)…");

            StashRow(driver, tab)!.RaiseEvent(new ContextRequestedEventArgs());
            await WaitForMenuItemAsync(driver, driver.Window, "Show changes");
            Assert.Empty(BoldItems(driver.Window));
            await CloseMenuAsync(driver, driver.Window, "Show changes");
        });
    }

    private static Button? BranchRow(WindowDriver driver, string name) =>
        driver.Window.GetVisualDescendants().OfType<Button>().SingleOrDefault(button =>
            button.Classes.Contains("it") && button.DataContext is BranchItem { Name: var value } && value == name);

    private static Border? RemoteRow(WindowDriver driver, string name) =>
        driver.Window.GetVisualDescendants().OfType<Border>().SingleOrDefault(border =>
            border.Classes.Contains("treeRow") && border.DataContext is SidebarRefItem { Name: var value } && value == name);

    private static Border? FolderRow(WindowDriver driver, string name) =>
        driver.Window.GetVisualDescendants().OfType<Border>().SingleOrDefault(border =>
            border.Classes.Contains("treeRow") && border.DataContext is SidebarFolderRow { FullName: var value } && value == name);

    private static Border? TagRow(WindowDriver driver, string name) =>
        driver.Window.GetVisualDescendants().OfType<Border>().SingleOrDefault(border =>
            border.Classes.Contains("treeRow") && border.DataContext is SidebarRefItem { Name: var value } && value == name);

    private static Button? SubmoduleButton(WindowDriver driver, SubmoduleItem item) =>
        driver.Window.GetVisualDescendants().OfType<Button>().SingleOrDefault(button =>
            ReferenceEquals(button.DataContext, item));

    private static Button? StashRow(WindowDriver driver, RepoTabViewModel tab) =>
        tab.Stashes.Count == 1
            ? driver.Window.GetVisualDescendants().OfType<Button>().SingleOrDefault(button =>
                button.DataContext is StashItem item && ReferenceEquals(item, tab.Stashes[0]))
            : null;

    private static IReadOnlyList<MenuItem> BoldItems(Control root) =>
        root.GetVisualDescendants().OfType<MenuItem>().Where(item => item.Classes.Contains(DefaultActionClass)).ToList();

    private static async Task<MenuItem> WaitForMenuItemAsync(WindowDriver driver, Control owner, string header)
    {
        MenuItem? found = null;
        await driver.WaitForAsync(
            () =>
            {
                found = owner.GetVisualDescendants().OfType<MenuItem>()
                    .LastOrDefault(item => Equals(item.Header, header) && item.Bounds.Width > 0);
                return found is not null;
            },
            () => $"{header} menu item");
        return found!;
    }

    private static async Task CloseMenuAsync(WindowDriver driver, Control root, string header)
    {
        var item = root.GetVisualDescendants().OfType<MenuItem>().LastOrDefault(entry => Equals(entry.Header, header));
        if (item is not null && TopLevel.GetTopLevel(item) is { } top)
        {
            top.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            if (top.IsVisible)
            {
                top.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            }
        }
        else
        {
            WindowDriver.Press(driver.Window, PhysicalKey.Escape);
        }

        await driver.WaitForAsync(
            () => !root.GetVisualDescendants().OfType<MenuItem>().Any(entry => Equals(entry.Header, header)),
            () => $"{header} menu item is still open");
    }

    private static async Task SelectCommitAsync(WindowDriver driver, string subject)
    {
        var tab = driver.Tab;
        var list = driver.Find<ListBox>("HistoryList");
        await driver.WaitForAsync(() => list.GetRealizedContainers().OfType<ListBoxItem>()
            .Any(row => row.DataContext is HistoryRow item && item.Subject == subject));
        var container = list.GetRealizedContainers().OfType<ListBoxItem>()
            .Single(row => row.DataContext is HistoryRow item && item.Subject == subject);
        WindowDriver.Click(container);
        await driver.WaitForAsync(() =>
            tab.CommitDetails.SelectedCommit?.Subject == subject
            && !tab.CommitDetails.IsCommitFilesStale
            && tab.CommitDetails.CommitFileRows is not null);
    }

    private static async Task SelectCommitFileAsync(WindowDriver driver, RepoTabViewModel tab, string path)
    {
        await driver.WaitForAsync(() =>
            !tab.CommitDetails.IsCommitFilesStale
            && tab.CommitDetails.CommitFileRows is { } rows
            && rows.Cast<ITreeRow>().OfType<CommitFileRow>().Any(item => item.File.Path == path));
        var row = tab.CommitDetails.CommitFileRows!.Cast<ITreeRow>().OfType<CommitFileRow>().Single(item => item.File.Path == path);
        tab.CommitDetails.SelectCommitRows([row]);
        await driver.WaitForAsync(() =>
            tab.CommitDetails.SelectedCommitRows.Count == 1
            && tab.CommitDetails.SelectedCommitRows[0] is CommitFileRow selected
            && selected.File.Path == path);
    }

    private static async Task SelectChangeFileAsync(WindowDriver driver, RepoTabViewModel tab, ListBox list, string path)
    {
        await driver.WaitForAsync(() => list.GetRealizedContainers().Any(row => row.DataContext is ChangeFileRow { File.Path: var item } && item == path));
        var container = list.GetRealizedContainers().Single(row => row.DataContext is ChangeFileRow { File.Path: var item } && item == path);
        WindowDriver.Click(container);
        await driver.WaitForAsync(() => tab.SelectedChangeRows.OfType<ChangeFileRow>().Any(row => row.File.Path == path));
    }
}
