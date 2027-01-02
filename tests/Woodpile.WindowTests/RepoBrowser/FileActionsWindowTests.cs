using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.ViewModels.Flows;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class FileActionsWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task BrowserActions_AtHead_OpenSaveCopyEditorAndFolderWork()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "hello\n");
        repo.Commit("First");
        var head = Head(repo);
        var savedTarget = Path.Combine(HeadlessApp.ProfileFolder, "saved-a.txt");
        await app.RunAsync(async driver =>
        {
            var browserDialogs = new ScriptedDialogs();
            var mainDialogs = UseDialogs(driver, browserDialogs);
            browserDialogs.SavePath = savedTarget;
            await driver.OpenAsync(repo, commits: 1);
            var (browser, model) = await OpenBrowserAsync(driver);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            await driver.WaitForAsync(() => !model.IsContentsLoading && model.HasContentsLines);

            var actionsButton = browser.FindControl<Button>("FileActionsButton")!;
            Assert.True(actionsButton.IsEffectivelyVisible);
            Assert.True(actionsButton.IsEnabled);
            Assert.Equal("File actions", Avalonia.Automation.AutomationProperties.GetName(actionsButton));
            Assert.Contains("Open, save or copy", ToolTip.GetTip(actionsButton) as string, StringComparison.Ordinal);

            var open = await OpenBrowserActionAsync(driver, browser, "Open");
            Assert.True(open.IsEnabled);
            Assert.Contains("temporary copy", ToolTip.GetTip(open) as string, StringComparison.Ordinal);
            Assert.Contains("Git LFS", ToolTip.GetTip(open) as string, StringComparison.Ordinal);
            open.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => app.Bin.OpenedFiles.Count == 1);
            var copy = Assert.Single(app.Bin.OpenedFiles);
            Assert.StartsWith(Path.Combine(HeadlessApp.ProfileFolder, "cache", "opened") + Path.DirectorySeparatorChar, copy, StringComparison.Ordinal);
            Assert.Equal("hello\n", await File.ReadAllTextAsync(copy));
            Assert.Equal("hello\n", await File.ReadAllTextAsync(Path.Combine(repo.RepoPath, "a.txt")));

            var copyPath = await OpenBrowserActionAsync(driver, browser, "Copy path");
            Assert.False(string.IsNullOrEmpty(ToolTip.GetTip(copyPath) as string));
            copyPath.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitForClipboardAsync(driver, browser, "a.txt");

            var copySha = await OpenBrowserActionAsync(driver, browser, "Copy SHA");
            Assert.Contains("SHA", ToolTip.GetTip(copySha) as string, StringComparison.Ordinal);
            copySha.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitForClipboardAsync(driver, browser, head);

            var editor = await OpenBrowserActionAsync(driver, browser, PlatformText.OpenInEditor("code"));
            Assert.True(editor.IsEnabled);
            Assert.Contains("working file", ToolTip.GetTip(editor) as string, StringComparison.Ordinal);
            Assert.Contains("uncommitted", ToolTip.GetTip(editor) as string, StringComparison.Ordinal);
            editor.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => app.Bin.EditedFiles.Count == 1);
            Assert.Equal(("code", Path.Combine(repo.RepoPath, "a.txt")), app.Bin.EditedFiles[0]);

            var show = await OpenBrowserActionAsync(driver, browser, PlatformText.ShowInFolder);
            Assert.True(show.IsEnabled);
            show.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => app.Bin.OpenedFolders.Count == 1);
            Assert.Equal(Path.GetFullPath(repo.RepoPath), app.Bin.OpenedFolders[0]);

            var save = await OpenBrowserActionAsync(driver, browser, "Save as…");
            Assert.Contains("exact bytes", ToolTip.GetTip(save) as string, StringComparison.Ordinal);
            save.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => File.Exists(savedTarget));
            Assert.Equal("hello\n", await File.ReadAllTextAsync(savedTarget));
            var picker = Assert.Single(browserDialogs.Shown.OfType<SaveFileDialogRequest>());
            Assert.Equal("a.txt", picker.SuggestedFileName);
            Assert.Empty(mainDialogs.Shown);
            await driver.WaitForAsync(() => model.FileActionStatus.Contains("Saved ", StringComparison.Ordinal));
            await driver.WaitForAsync(() => browser.GetVisualDescendants().OfType<TextBlock>()
                .Any(text => text.IsEffectivelyVisible && string.Equals(text.Text, model.FileActionStatus, StringComparison.Ordinal)));
            Assert.DoesNotContain("Saved ", driver.ViewModel.StatusMessage, StringComparison.Ordinal);

            var existingTarget = Path.Combine(HeadlessApp.ProfileFolder, "existing-a.txt");
            File.WriteAllText(existingTarget, "keep");
            browserDialogs.SavePath = existingTarget;
            browserDialogs.ConfirmAnswer = false;
            var saveExisting = await OpenBrowserActionAsync(driver, browser, "Save as…");
            saveExisting.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => browserDialogs.Shown.OfType<ConfirmRequest>().Any());
            var confirm = browserDialogs.Shown.OfType<ConfirmRequest>().Last();
            Assert.True(confirm.Dangerous);
            Assert.Contains(existingTarget, confirm.Question, StringComparison.Ordinal);
            Assert.Equal("keep", await File.ReadAllTextAsync(existingTarget));

            browserDialogs.ConfirmAnswer = true;
            saveExisting = await OpenBrowserActionAsync(driver, browser, "Save as…");
            saveExisting.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => File.ReadAllText(existingTarget) == "hello\n");
            Assert.Empty(mainDialogs.Shown);
        });
    }

    [Fact]
    public async Task BrowserActions_AtOlderCommit_UseTheFixedSnapshotAndDisableTheEditor()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "old\n");
        repo.WriteFile("b.txt", "other\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("a.txt", "new\n");
        repo.Commit("Second");
        repo.WriteFile("a.txt", "working\n");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            await SelectCommitAsync(driver, "First");
            await SelectCommitFileAsync(driver, tab, "a.txt");
            driver.Find<ListBox>("CommitFilesList").RaiseEvent(new ContextRequestedEventArgs());
            var browserEntry = await FindMenuItemAsync(driver, driver.Window, "File history at this commit in Browse files");
            browserEntry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => Browsers().Count == 1);
            var browser = Browsers().Single();
            var model = Assert.IsType<RepoBrowserViewModel>(browser.DataContext);
            await driver.WaitForAsync(
                () => model.CommitSha == first
                    && model.SelectedRow?.Path == "a.txt"
                    && model.DetailMode == BrowserDetailMode.History
                    && model.History is { IsLoading: false, Entries.Count: > 0 },
                () => $"commit={model.CommitSha} first={first} row={model.SelectedRow?.Path} mode={model.DetailMode} "
                    + $"history={model.History?.IsLoading}/{model.History?.Entries.Count} banner={model.Banner}");

            var editor = await OpenBrowserActionAsync(driver, browser, PlatformText.OpenInEditor("code"));
            Assert.False(editor.IsEnabled);
            Assert.Contains("current HEAD", ToolTip.GetTip(editor) as string, StringComparison.Ordinal);

            var copySha = await OpenBrowserActionAsync(driver, browser, "Copy SHA");
            copySha.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitForClipboardAsync(driver, browser, first);

            var open = await OpenBrowserActionAsync(driver, browser, "Open");
            Assert.True(open.IsEnabled);
            open.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => app.Bin.OpenedFiles.Count == 1);
            Assert.Equal("old\n", await File.ReadAllTextAsync(app.Bin.OpenedFiles[0]));
            Assert.Equal("working\n", await File.ReadAllTextAsync(Path.Combine(repo.RepoPath, "a.txt")));
        });
    }

    [Fact]
    public async Task BrowserActions_TreeContextMenu_WorksWithKeyboardAndAtMinimumSize()
    {
        using var repo = new TempRepo();
        const string longName = "a-very-long-file-name-used-to-check-the-browser-actions-header.txt";
        repo.WriteFile(longName, "long\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            var (browser, model) = await OpenBrowserAsync(driver);
            await ClickTreeRowAsync(driver, browser, model, longName);
            browser.Width = browser.MinWidth;
            browser.Height = browser.MinHeight;
            browser.UpdateLayout();
            browser.Activate();
            await driver.WaitForAsync(() => browser.IsActive && Math.Abs(browser.ClientSize.Width - browser.MinWidth) < 1);

            var actionsButton = browser.FindControl<Button>("FileActionsButton")!;
            Assert.True(actionsButton.IsEffectivelyVisible);
            Assert.True(actionsButton.IsEnabled);
            Assert.True(actionsButton.Bounds.Width > 0);
            var corner = actionsButton.TranslatePoint(new Point(actionsButton.Bounds.Width, 0), browser);
            Assert.NotNull(corner);
            Assert.True(corner.Value.X <= browser.Bounds.Width + 0.5, $"Actions button ends at {corner.Value.X:0.0}, window is {browser.Bounds.Width:0.0} wide.");
            Assert.True(corner.Value.X > 0);

            var menu = await OpenBrowserActionAsync(driver, browser, "Open");
            Assert.True(menu.IsEnabled);
            foreach (var header in new[] { "Open", "Save as…", PlatformText.OpenInEditor("code"), PlatformText.ShowInFolder, "Copy path", "Copy SHA" })
            {
                var item = await FindMenuItemAsync(driver, browser, header);
                Assert.False(string.IsNullOrWhiteSpace(ToolTip.GetTip(item) as string), $"{header} has no tooltip.");
            }

            // Close the flyout and open the same actions from the tree with Shift+F10.
            WindowDriver.Press(browser, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !browser.GetVisualDescendants().OfType<MenuItem>().Any());
            var treeList = browser.FindControl<ListBox>("TreeList")!;
            var row = model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Name == longName);
            var container = Assert.IsType<ListBoxItem>(treeList.ContainerFromItem(row));
            WindowDriver.Click(container);
            await driver.WaitForAsync(() => treeList.IsKeyboardFocusWithin);
            WindowDriver.Press(browser, PhysicalKey.F10, RawInputModifiers.Shift);
            var copyPath = await FindMenuItemAsync(driver, browser, "Copy path");
            copyPath.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitForClipboardAsync(driver, browser, longName);
        });
    }

    [Fact]
    public async Task BrowserActions_ClosedDuringPicker_WritesNothing()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "hello\n");
        repo.Commit("First");
        var target = Path.Combine(HeadlessApp.ProfileFolder, "closed-picker.txt");
        await app.RunAsync(async driver =>
        {
            var dialogs = UseDialogs(driver);
            dialogs.SavePath = target;
            await driver.OpenAsync(repo, commits: 1);
            var (browser, model) = await OpenBrowserAsync(driver);
            await ClickTreeRowAsync(driver, browser, model, "a.txt");
            dialogs.WhilePicking = async () =>
            {
                browser.Close();
                await driver.ConfirmCloseAsync(browser);
                await driver.WaitForAsync(() => Browsers().Count == 0);
            };
            var save = await OpenBrowserActionAsync(driver, browser, "Save as…");
            save.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => Browsers().Count == 0);
            await driver.WaitForIdleAsync();

            Assert.False(File.Exists(target));
            Assert.Empty(dialogs.Shown.OfType<ConfirmRequest>());
            Assert.Empty(dialogs.Shown.OfType<ShownErrorData>());
        });
    }

    [Fact]
    public async Task MainCommitFileMenu_ActionsUseSnapshotAndHeadState()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        var first = Head(repo);
        repo.WriteFile("a.txt", "two\n");
        repo.Commit("Second");
        var head = Head(repo);
        repo.WriteFile("a.txt", "working\n");
        var savedTarget = Path.Combine(HeadlessApp.ProfileFolder, "commit-save.txt");
        await app.RunAsync(async driver =>
        {
            var dialogs = UseDialogs(driver);
            dialogs.SavePath = savedTarget;
            var tab = await driver.OpenAsync(repo, commits: 2);
            tab.SetRefreshMode(RefreshMode.Paused);
            await driver.WaitForIdleAsync();
            await SelectCommitAsync(driver, "First");
            await SelectCommitFileAsync(driver, tab, "a.txt");
            await driver.WaitForAsync(() => tab.CommitDetails.DiffLines is not null);
            await driver.WaitForIdleAsync();

            // The menu state comes from memory and the disk, not from a git call that must finish.
            var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.Session.Runner.StartGate = gate.Task;
            OpenMainMenu(driver, "CommitFilesList");
            var open = await FindMenuItemAsync(driver, driver.Window, "Open");
            Assert.True(open.IsEnabled);
            var save = await FindMenuItemAsync(driver, driver.Window, "Save as…");
            Assert.True(save.IsEnabled);
            var copySha = await FindMenuItemAsync(driver, driver.Window, "Copy SHA");
            Assert.True(copySha.IsEnabled);
            var copyPath = await FindMenuItemAsync(driver, driver.Window, "Copy path");
            Assert.True(copyPath.IsEnabled);
            Assert.False(string.IsNullOrWhiteSpace(ToolTip.GetTip(copySha) as string));
            var editor = await FindMenuItemAsync(driver, driver.Window, PlatformText.OpenInEditor("code"));
            Assert.False(editor.IsEnabled);
            Assert.Contains("current HEAD", ToolTip.GetTip(editor) as string, StringComparison.Ordinal);
            var show = await FindMenuItemAsync(driver, driver.Window, PlatformText.ShowInFolder);
            Assert.True(show.IsEnabled);
            tab.Session.Runner.StartGate = Task.CompletedTask;
            gate.SetResult(string.Empty);

            copySha.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitForMainClipboardAsync(driver, first);
            OpenMainMenu(driver, "CommitFilesList");
            open = await FindMenuItemAsync(driver, driver.Window, "Open");
            open.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => app.Bin.OpenedFiles.Count == 1);
            Assert.Equal("one\n", await File.ReadAllTextAsync(app.Bin.OpenedFiles[0]));

            await SelectCommitAsync(driver, "Second");
            await SelectCommitFileAsync(driver, tab, "a.txt");
            OpenMainMenu(driver, "CommitFilesList");
            editor = await FindMenuItemAsync(driver, driver.Window, PlatformText.OpenInEditor("code"));
            Assert.True(editor.IsEnabled);
            Assert.Contains("uncommitted", ToolTip.GetTip(editor) as string, StringComparison.Ordinal);
            editor.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => app.Bin.EditedFiles.Count == 1);
            Assert.Equal(("code", Path.Combine(repo.RepoPath, "a.txt")), app.Bin.EditedFiles[0]);

            OpenMainMenu(driver, "CommitFilesList");
            show = await FindMenuItemAsync(driver, driver.Window, PlatformText.ShowInFolder);
            show.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => app.Bin.OpenedFolders.Count == 1);
            Assert.Equal(Path.GetFullPath(repo.RepoPath), app.Bin.OpenedFolders[0]);

            OpenMainMenu(driver, "CommitFilesList");
            copyPath = await FindMenuItemAsync(driver, driver.Window, "Copy path");
            copyPath.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitForMainClipboardAsync(driver, "a.txt");

            OpenMainMenu(driver, "CommitFilesList");
            save = await FindMenuItemAsync(driver, driver.Window, "Save as…");
            save.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => File.Exists(savedTarget));
            Assert.Equal("two\n", await File.ReadAllTextAsync(savedTarget));
            Assert.Equal("a.txt", Assert.Single(dialogs.Shown.OfType<SaveFileDialogRequest>()).SuggestedFileName);
            Assert.Contains("Saved ", driver.ViewModel.StatusMessage, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task MainChangesMenu_UsesWorkingPath_DangerousFileAsksAndMissingFileExplains()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("gone.txt", "gone\n");
        repo.Commit("First");
        repo.WriteFile("a.txt", "changed\n");
        File.Delete(Path.Combine(repo.RepoPath, "gone.txt"));
        repo.WriteFile("run.sh", "echo hi\n");
        await app.RunAsync(async driver =>
        {
            var dialogs = UseDialogs(driver);
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.SetRefreshMode(RefreshMode.Paused);
            driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            var list = driver.Find<ListBox>("UnstagedChangesList");
            await driver.WaitForAsync(() =>
                tab.IsChangesView
                && list.GetRealizedContainers().Any(row => row.DataContext is ChangeFileRow { File.Path: "a.txt" })
                && list.GetRealizedContainers().Any(row => row.DataContext is ChangeFileRow { File.Path: "run.sh" })
                && list.GetRealizedContainers().Any(row => row.DataContext is ChangeFileRow { File.Path: "gone.txt" }));

            await SelectChangeFileAsync(driver, tab, list, "a.txt");
            await driver.WaitForAsync(() => tab.CommitDetails.DiffLines is not null);
            await driver.WaitForIdleAsync();
            var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.Session.Runner.StartGate = gate.Task;
            OpenChangesMenu(driver);
            var open = await FindMenuItemAsync(driver, driver.Window, "Open");
            Assert.True(open.IsEnabled);
            Assert.True((await FindMenuItemAsync(driver, driver.Window, PlatformText.OpenInEditor("code"))).IsEnabled);
            Assert.True((await FindMenuItemAsync(driver, driver.Window, PlatformText.ShowInFolder)).IsEnabled);
            Assert.True((await FindMenuItemAsync(driver, driver.Window, "Copy path")).IsEnabled);
            Assert.DoesNotContain(
                driver.Window.GetVisualDescendants().OfType<MenuItem>(),
                item => Equals(item.Header, "Save as…") || Equals(item.Header, "Copy SHA"));
            tab.Session.Runner.StartGate = Task.CompletedTask;
            gate.SetResult(string.Empty);
            open.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => app.Bin.OpenedFiles.Count == 1);
            Assert.Equal(Path.Combine(repo.RepoPath, "a.txt"), app.Bin.OpenedFiles[0]);

            await SelectChangeFileAsync(driver, tab, list, "run.sh");
            OpenChangesMenu(driver);
            open = await FindMenuItemAsync(driver, driver.Window, "Open");
            open.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => dialogs.Shown.OfType<ConfirmRequest>().Any());
            Assert.True(dialogs.Shown.OfType<ConfirmRequest>().Last().Dangerous);
            Assert.Single(app.Bin.OpenedFiles);
            dialogs.ConfirmAnswer = true;
            OpenChangesMenu(driver);
            open = await FindMenuItemAsync(driver, driver.Window, "Open");
            open.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => app.Bin.OpenedFiles.Count == 2);
            Assert.Equal(Path.Combine(repo.RepoPath, "run.sh"), app.Bin.OpenedFiles[1]);

            await SelectChangeFileAsync(driver, tab, list, "gone.txt");
            OpenChangesMenu(driver);
            var missingOpen = await FindMenuItemAsync(driver, driver.Window, "Open");
            Assert.False(missingOpen.IsEnabled);
            Assert.Equal(RepositoryPathSafety.MissingFileReason, ToolTip.GetTip(missingOpen));
            Assert.False((await FindMenuItemAsync(driver, driver.Window, PlatformText.OpenInEditor("code"))).IsEnabled);
            Assert.False((await FindMenuItemAsync(driver, driver.Window, PlatformText.ShowInFolder)).IsEnabled);
            Assert.True((await FindMenuItemAsync(driver, driver.Window, "Copy path")).IsEnabled);
        });
    }

    [Fact]
    public async Task MainCommitFileMenu_ComparisonAndDeletedFile_ExplainDisabledActions()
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
            var rows = tab.HistoryItems!.Cast<HistoryRow>().ToArray();
            await tab.CommitDetails.ShowCommitComparisonAsync(rows[1], rows[0]);
            await driver.WaitForAsync(() => tab.CommitDetails.IsComparingCommits && !tab.CommitDetails.IsCommitFilesStale && tab.CommitDetails.CommitFileRows is not null);
            await SelectCommitFileAsync(driver, tab, "a.txt");
            OpenMainMenu(driver, "CommitFilesList");
            var open = await FindMenuItemAsync(driver, driver.Window, "Open");
            Assert.False(open.IsEnabled);
            Assert.Contains("Select one commit", ToolTip.GetTip(open) as string, StringComparison.Ordinal);
            Assert.False((await FindMenuItemAsync(driver, driver.Window, "Save as…")).IsEnabled);
            Assert.False((await FindMenuItemAsync(driver, driver.Window, "Copy SHA")).IsEnabled);
            Assert.False((await FindMenuItemAsync(driver, driver.Window, PlatformText.OpenInEditor("code"))).IsEnabled);
            Assert.True((await FindMenuItemAsync(driver, driver.Window, "Copy path")).IsEnabled);

            var second = tab.HistoryItems!.Cast<HistoryRow>().Single(row => row.Subject == "Second");
            await tab.CommitDetails.ShowSingleCommitAsync(second);
            await driver.WaitForAsync(() =>
                !tab.CommitDetails.IsComparingCommits
                && tab.CommitDetails.SelectedCommit?.Subject == "Second"
                && !tab.CommitDetails.IsCommitFilesStale
                && tab.CommitDetails.CommitFileRows is not null);
            await SelectCommitFileAsync(driver, tab, "gone.txt");
            OpenMainMenu(driver, "CommitFilesList");
            open = await FindMenuItemAsync(driver, driver.Window, "Open");
            Assert.False(open.IsEnabled);
            Assert.Equal("This file does not exist at this commit.", ToolTip.GetTip(open));
            Assert.False((await FindMenuItemAsync(driver, driver.Window, "Save as…")).IsEnabled);
            Assert.True((await FindMenuItemAsync(driver, driver.Window, "Copy SHA")).IsEnabled);
            var editor = await FindMenuItemAsync(driver, driver.Window, PlatformText.OpenInEditor("code"));
            Assert.False(editor.IsEnabled);
            Assert.Equal("This file does not exist at this commit.", ToolTip.GetTip(editor));
            Assert.False((await FindMenuItemAsync(driver, driver.Window, PlatformText.ShowInFolder)).IsEnabled);
            Assert.True((await FindMenuItemAsync(driver, driver.Window, "Copy path")).IsEnabled);
        });
    }

    private static void CloseMenus(WindowDriver driver)
    {
        if (driver.Window.GetVisualDescendants().OfType<MenuItem>().Any())
        {
            WindowDriver.Press(driver.Window, PhysicalKey.Escape);
        }
    }

    private static void OpenMainMenu(WindowDriver driver, string listName)
    {
        CloseMenus(driver);
        driver.Find<ListBox>(listName).RaiseEvent(new ContextRequestedEventArgs());
    }

    private static void OpenChangesMenu(WindowDriver driver) => OpenMainMenu(driver, "UnstagedChangesList");

    private static ScriptedDialogs UseDialogs(WindowDriver driver, ScriptedDialogs? browserDialogs = null)
    {
        var dialogs = new ScriptedDialogs();
        DialogsOf(driver.ViewModel) = dialogs;
        FileActionsOf(driver.ViewModel) = null;
        var browserWindows = new RepoBrowserWindows(driver.ViewModel, _ => Task.CompletedTask)
        {
            DialogsFactory = _ => browserDialogs ?? dialogs,
        };
        BrowserWindowsOf(driver.Window) = browserWindows;
        return dialogs;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_dialogs")]
    private static extern ref IDialogs DialogsOf(MainWindowViewModel viewModel);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_fileActions")]
    private static extern ref FileActionsFlow? FileActionsOf(MainWindowViewModel viewModel);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_browserWindows")]
    private static extern ref RepoBrowserWindows? BrowserWindowsOf(MainWindow window);

    private static string Head(TempRepo repo) => repo.Run("rev-parse", "HEAD").StandardOutput.Trim();

    private static IClassicDesktopStyleApplicationLifetime Desktop() =>
        Assert.IsAssignableFrom<IClassicDesktopStyleApplicationLifetime>(Avalonia.Application.Current?.ApplicationLifetime);

    private static IReadOnlyList<RepoBrowserWindow> Browsers() => Desktop().Windows.OfType<RepoBrowserWindow>().ToList();

    private static async Task<(RepoBrowserWindow Browser, RepoBrowserViewModel Model)> OpenBrowserAsync(WindowDriver driver)
    {
        driver.Press(PhysicalKey.E, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
        RepoBrowserWindow? browser = null;
        await driver.WaitForAsync(() => (browser = Browsers().SingleOrDefault()) is { IsActive: true });
        var model = Assert.IsType<RepoBrowserViewModel>(browser!.DataContext);
        await driver.WaitForAsync(() => model.CommitSha.Length > 0 && !model.IsContentsLoading);
        return (browser, model);
    }

    private static async Task ClickTreeRowAsync(
        WindowDriver driver,
        RepoBrowserWindow browser,
        RepoBrowserViewModel model,
        string name)
    {
        var list = browser.FindControl<ListBox>("TreeList")!;
        await driver.WaitForAsync(() => model.Rows.Cast<RepoTreeRow>().Any(row => row.Name == name));
        var row = model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Name == name);
        list.ScrollIntoView(row);
        list.UpdateLayout();
        var container = Assert.IsType<ListBoxItem>(list.ContainerFromItem(row));
        WindowDriver.Click(container);
        await driver.WaitForAsync(() => ReferenceEquals(model.SelectedRow, row) || model.SelectedRow?.Path == row.Path);
    }

    private static async Task<MenuItem> OpenBrowserActionAsync(WindowDriver driver, RepoBrowserWindow browser, string header)
    {
        if (browser.GetVisualDescendants().OfType<MenuItem>().Any())
        {
            WindowDriver.Press(browser, PhysicalKey.Escape);
        }

        var button = browser.FindControl<Button>("FileActionsButton")!;
        WindowDriver.Click(button);
        return await FindMenuItemAsync(driver, browser, header);
    }

    private static async Task<MenuItem> FindMenuItemAsync(WindowDriver driver, Control owner, string header)
    {
        MenuItem? found = null;
        await driver.WaitForAsync(
            () =>
            {
                found = owner.GetVisualDescendants().OfType<MenuItem>()
                    .LastOrDefault(item => Equals(item.Header, header));
                return found is not null;
            },
            () => $"{header} menu item");
        return found!;
    }

    private static async Task SelectCommitAsync(WindowDriver driver, string subject)
    {
        CloseMenus(driver);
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
        CloseMenus(driver);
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
        CloseMenus(driver);
        await driver.WaitForAsync(() => list.GetRealizedContainers().Any(row => row.DataContext is ChangeFileRow { File.Path: var item } && item == path));
        var container = list.GetRealizedContainers().Single(row => row.DataContext is ChangeFileRow { File.Path: var item } && item == path);
        WindowDriver.Click(container);
        await driver.WaitForAsync(() => tab.SelectedChangeRows.OfType<ChangeFileRow>().Any(row => row.File.Path == path));
    }

    private static async Task WaitForClipboardAsync(WindowDriver driver, RepoBrowserWindow browser, string expected)
    {
        var clipboard = TopLevel.GetTopLevel(browser)?.Clipboard
            ?? throw new InvalidOperationException("The headless app has no clipboard.");
        await driver.WaitForAsync(() => clipboard.TryGetTextAsync().GetAwaiter().GetResult() == expected);
    }

    private static async Task WaitForMainClipboardAsync(WindowDriver driver, string expected)
    {
        var clipboard = TopLevel.GetTopLevel(driver.Window)?.Clipboard
            ?? throw new InvalidOperationException("The headless app has no clipboard.");
        await driver.WaitForAsync(() => clipboard.TryGetTextAsync().GetAwaiter().GetResult() == expected);
    }

    private sealed class ScriptedDialogs : IDialogs
    {
        public string? SavePath { get; set; }

        public bool ConfirmAnswer { get; set; }

        public Func<Task>? WhilePicking { get; set; }

        public List<object> Shown { get; } = [];

        public Task<FetchDialogResult?> ShowFetchAsync(FetchDialogRequest request) => throw new NotSupportedException();

        public Task<PushDialogResult?> ShowPushAsync(PushDialogRequest request) => throw new NotSupportedException();

        public Task<PullDialogResult?> ShowPullAsync(PullDialogRequest request) => throw new NotSupportedException();

        public Task<MergeDialogResult?> ShowMergeAsync(MergeDialogRequest request) => throw new NotSupportedException();

        public Task<BranchDialogResult?> ShowBranchAsync(BranchDialogRequest request) => throw new NotSupportedException();

        public Task<CheckoutRemoteDialogResult?> ShowCheckoutRemoteAsync(CheckoutRemoteDialogRequest request) => throw new NotSupportedException();

        public Task<NewTagDialogResult?> ShowNewTagAsync(NewTagDialogRequest request) => throw new NotSupportedException();

        public Task<DeleteTagDialogResult?> ShowDeleteTagAsync(DeleteTagDialogRequest request) => throw new NotSupportedException();

        public Task<StashFile?> ShowStashFileAsync(StashFileDialogRequest request) => throw new NotSupportedException();

        public Task<StashDialogResult?> ShowStashAsync(StashDialogRequest request) => throw new NotSupportedException();

        public Task<WorktreeCreateDialogResult?> ShowWorktreeCreateAsync(WorktreeCreateDialogRequest request) => throw new NotSupportedException();

        public Task<DeleteWorktreeDialogResult?> ShowDeleteWorktreeAsync(DeleteWorktreeDialogRequest request) => throw new NotSupportedException();

        public Task<WorktreeMetadata?> ShowWorktreeLabelsAsync(WorktreeLabelsDialogRequest request) => throw new NotSupportedException();

        public Task<RewriteBackupsDialogResult?> ShowRewriteBackupsAsync(RewriteBackupsDialogRequest request) => throw new NotSupportedException();

        public Task<RebasePlan?> ShowInteractiveRebaseAsync(InteractiveRebaseDialogRequest request) => throw new NotSupportedException();

        public Task<DiscardCopiesDialogResult?> ShowDiscardCopiesAsync(DiscardCopiesDialogRequest request) => throw new NotSupportedException();

        public Task<SnapshotsDialogResult?> ShowSnapshotsAsync(SnapshotsDialogRequest request) => throw new NotSupportedException();

        public Task<LostFoundDialogResult?> ShowLostFoundAsync(LostFoundDialogRequest request) => throw new NotSupportedException();

        public Task<string?> ShowRestoreBranchAsync(RestoreBranchDialogRequest request) => throw new NotSupportedException();

        public Task<string?> ShowCommitMessageAsync(CommitMessageDialogRequest request) => throw new NotSupportedException();

        public Task<CommitGuardDialogResult?> ShowCommitGuardAsync(CommitGuardDialogRequest request) => throw new NotSupportedException();

        public Task ShowDiffPreviewAsync(DiffPreviewDialogRequest request) => throw new NotSupportedException();

        public Task ShowDiffWindowAsync(DiffWindowDialogRequest request) => throw new NotSupportedException();

        public Task<string?> ShowBranchCompareAsync(BranchCompareDialogRequest request) => throw new NotSupportedException();

        public Task<string?> ShowRecentRepositoriesAsync(RecentRepositoriesDialogRequest request) => throw new NotSupportedException();

        public Task<OpenRepositoryDialogResult?> ShowOpenRepositoryAsync(OpenRepositoryDialogRequest request) => throw new NotSupportedException();

        public Task<bool> ConfirmAsync(ConfirmRequest request)
        {
            Shown.Add(request);
            return Task.FromResult(ConfirmAnswer);
        }

        public Task<ConfirmOptionResult> ConfirmOptionAsync(ConfirmOptionRequest request) => throw new NotSupportedException();

        public async Task<string?> PickSaveFileAsync(SaveFileDialogRequest request)
        {
            Shown.Add(request);
            if (WhilePicking is not null)
            {
                await WhilePicking();
            }

            return SavePath;
        }

        public Task ShowErrorAsync(string title, string message)
        {
            Shown.Add(new ShownErrorData(title, message));
            return Task.CompletedTask;
        }
    }

    private sealed record ShownErrorData(string Title, string Message);
}
