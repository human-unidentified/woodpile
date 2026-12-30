using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class BranchCompareWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Dialog_ShowsCommitsOnBothSides_LoadsTheFirstFile_AndClickingAFileLoadsItsDiff()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            var view = ViewOf(dialog);
            var currentList = List(view, "CurrentCommitsList");
            var selectedList = List(view, "SelectedCommitsList");
            var filesList = List(view, "FilesList");

            await driver.WaitForAsync(() => currentList.GetRealizedContainers().Any() && selectedList.GetRealizedContainers().Any());
            Assert.Equal("Only in main", viewModel.CurrentSectionTitle);
            Assert.Equal("Only in feature", viewModel.SelectedSectionTitle);
            Assert.Equal("1 commit", viewModel.CurrentCountText);
            Assert.Equal("2 commits", viewModel.SelectedCountText);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Only in main");
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Only in feature");
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "main...feature");
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Select a commit to open it in History.");
            var changedFilesHeader = dialog.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Changed files");
            Assert.Equal("Changed files", ToolTip.GetTip(changedFilesHeader));

            // Focus starts in the commit list, on the first commit.
            await driver.WaitForAsync(
                () => currentList.IsKeyboardFocusWithin && currentList.SelectedIndex == 0,
                () => $"focused: {dialog.FocusManager?.GetFocusedElement()}");
            Assert.Equal("Main one", viewModel.CurrentCommits[0].Subject);
            Assert.Equal("Feature two", viewModel.SelectedCommits[0].Subject);
            Assert.Equal("Feature one", viewModel.SelectedCommits[1].Subject);

            // The first file is selected and its diff is shown.
            await driver.WaitForAsync(() => viewModel.DiffLines is { Count: > 0 });
            Assert.Contains(viewModel.DiffLines!, line => line.Text == "feature two");
            var diffPane = dialog.GetVisualDescendants().OfType<DiffPane>().Single();
            var diffTitle = diffPane.GetVisualDescendants().OfType<TextBlock>().First(text => text.Text == viewModel.DiffHeader);
            Assert.Equal(viewModel.DiffHeader, ToolTip.GetTip(diffTitle));
            var files = await WaitForFileRowsAsync(driver, filesList);
            Assert.Equal(2, files.Count);
            var otherRow = files.Single(row => row.DataContext is CommitFileRow { File.Path: "other.txt" });
            WindowDriver.Click(otherRow);
            await driver.WaitForAsync(() => viewModel.DiffHeader == "other.txt");
            await driver.WaitForAsync(() => viewModel.DiffLines?.Any(line => line.Text == "other content") == true);

            WindowDriver.Press(dialog, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await flow;
        });
    }

    [Fact]
    public async Task Tab_ReachesTheFileListAndCloseButton()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            var view = ViewOf(dialog);
            var currentList = List(view, "CurrentCommitsList");
            var filesList = List(view, "FilesList");
            var close = dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Close"));
            Assert.True(close.IsDefault);
            Assert.True(close.IsCancel);

            await driver.WaitForAsync(() => currentList.IsKeyboardFocusWithin);
            for (var step = 0; step < 12 && !filesList.IsKeyboardFocusWithin; step++)
            {
                WindowDriver.Press(dialog, PhysicalKey.Tab);
                dialog.UpdateLayout();
            }

            Assert.True(filesList.IsKeyboardFocusWithin, $"focused: {dialog.FocusManager?.GetFocusedElement()}");
            for (var step = 0; step < 12 && !close.IsFocused; step++)
            {
                WindowDriver.Press(dialog, PhysicalKey.Tab);
                dialog.UpdateLayout();
            }

            Assert.True(close.IsFocused, $"focused: {dialog.FocusManager?.GetFocusedElement()}");
            WindowDriver.Press(dialog, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await flow;
        });
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(120, true)]
    public async Task EmptyCommitSections_FitTheirColumnAndShowTheFullTextInTooltips(int nameLength, bool trims)
    {
        using var repo = new TempRepo();
        var current = new string('m', nameLength);
        var selected = new string('w', nameLength);
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Base");
        repo.Run("branch", "-m", current);
        repo.Branch(selected);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var flow = driver.ViewModel.BranchCompare.CompareLocalBranchAsync(tab, selected);
            var dialog = await driver.WaitForDialogAsync<BranchCompareDialog>();
            var view = ViewOf(dialog);
            var model = Assert.IsType<BranchCompareViewModel>(view.DataContext);
            await driver.WaitForAsync(() => !model.IsLoading);

            void CheckEmptyHint(string text, string listName)
            {
                var hint = view.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == text);
                Assert.True(hint.IsVisible);
                Assert.Equal(text, ToolTip.GetTip(hint));
                Assert.InRange(hint.Bounds.Width, 1, List(view, listName).Bounds.Width);
                Assert.Equal(trims, Assert.Single(hint.TextLayout.TextLines).HasCollapsed);
            }

            CheckEmptyHint(model.CurrentEmptyText, "CurrentCommitsList");
            CheckEmptyHint(model.SelectedEmptyText, "SelectedCommitsList");

            dialog.Width = dialog.MinWidth;
            dialog.Height = dialog.MinHeight;
            await driver.WaitForAsync(() => Math.Abs(dialog.ClientSize.Width - dialog.MinWidth) < 1);
            CheckEmptyHint(model.CurrentEmptyText, "CurrentCommitsList");
            CheckEmptyHint(model.SelectedEmptyText, "SelectedCommitsList");

            WindowDriver.Press(dialog, PhysicalKey.Escape);
            await flow;
        });
    }

    [Fact]
    public async Task ClickingACommit_ClosesTheDialogAndOpensThatCommitInHistory()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var featureTwo = repo.Run("rev-parse", "feature").StandardOutput.Trim();
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            var view = ViewOf(dialog);
            var selectedList = List(view, "SelectedCommitsList");
            await driver.WaitForAsync(() => selectedList.GetRealizedContainers().Any());
            var row = selectedList.GetRealizedContainers()
                .OfType<ListBoxItem>()
                .Single(item => item.DataContext is BranchCompareCommitItem { Subject: "Feature two" });

            ClickAndClose(row);

            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await flow;
            await driver.WaitForAsync(
                () => tab.CommitDetails.SelectedCommit?.Sha == featureTwo,
                () => $"selected: {tab.CommitDetails.SelectedCommit?.Subject ?? "none"}");
            Assert.Equal("Feature two", tab.CommitDetails.SelectedCommit?.Subject);
        });
    }

    [Fact]
    public async Task EnterOnACommit_ClosesTheDialogAndOpensThatCommitInHistory()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var mainSha = repo.Run("rev-parse", "main").StandardOutput.Trim();
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            var view = ViewOf(dialog);
            var currentList = List(view, "CurrentCommitsList");
            await driver.WaitForAsync(() => currentList.IsKeyboardFocusWithin && currentList.SelectedIndex == 0);

            WindowDriver.Press(dialog, PhysicalKey.Enter);

            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await flow;
            await driver.WaitForAsync(() => tab.CommitDetails.SelectedCommit?.Sha == mainSha);
            Assert.Equal("Main one", tab.CommitDetails.SelectedCommit?.Subject);
        });
    }

    [Fact]
    public async Task Escape_ClosesWithoutChangingTheHistorySelection_AndDisposesTheViewModel()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var selectedBefore = tab.CommitDetails.SelectedCommit?.Sha;
            Assert.NotNull(selectedBefore);
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            Assert.NotEmpty(viewModel.CurrentCommits);
            Assert.NotEmpty(viewModel.SelectedCommits);
            Assert.NotNull(viewModel.FileRows);
            Assert.NotNull(viewModel.DiffLines);

            WindowDriver.Press(dialog, PhysicalKey.Escape);

            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await flow;
            Assert.Equal(selectedBefore, tab.CommitDetails.SelectedCommit?.Sha);
            Assert.Empty(viewModel.CurrentCommits);
            Assert.Empty(viewModel.SelectedCommits);
            Assert.Empty(viewModel.ChangedFiles);
            Assert.Null(viewModel.FileRows);
            Assert.Null(viewModel.SelectedFileRow);
            Assert.Null(viewModel.DiffLines);
            Assert.False(viewModel.HasDiffPlaceholder);
        });
    }

    // The click closes and disposes the dialog, so do not move the pointer again after the release.
    private static void ClickAndClose(Control control)
    {
        var window = WindowDriver.WindowOf(control);
        var point = WindowDriver.CenterOf(control);
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }

    [Fact]
    public async Task EscapeWhileADiffLoads_ClosesAndIgnoresTheLateResult()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.Session.Runner.StartGate = gate.Task;
            try
            {
                viewModel.Diff.IgnoreWhitespaceChanges = true;
                await driver.WaitForAsync(() => viewModel.IsDiffLoading);

                WindowDriver.Press(dialog, PhysicalKey.Escape);

                await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
                await flow;
                Assert.False(viewModel.IsDiffLoading);
                Assert.Empty(viewModel.CurrentCommits);
                Assert.Null(viewModel.DiffLines);
            }
            finally
            {
                tab.Session.Runner.StartGate = Task.CompletedTask;
                gate.TrySetResult();
            }
        });
    }

    [Fact]
    public async Task TabToCloseWhileLoading_KeepsFocusOnClose_AndEnterCloses()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var mainSha = repo.Run("rev-parse", "main").StandardOutput.Trim();
            var featureSha = repo.Run("rev-parse", "feature").StandardOutput.Trim();
            var viewModel = driver.ViewModel.CreateBranchCompareViewModel(
                tab,
                "main",
                mainSha,
                "feature",
                featureSha);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.Session.Runner.StartGate = gate.Task;
            var dialog = new BranchCompareDialog(new BranchCompareDialogRequest(viewModel));
            var shown = dialog.ShowDialog<string?>(driver.Window);
            try
            {
                await driver.WaitForDialogAsync<BranchCompareDialog>();
                var close = dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Close"));
                for (var step = 0; step < 12 && !close.IsFocused; step++)
                {
                    WindowDriver.Press(dialog, PhysicalKey.Tab);
                    dialog.UpdateLayout();
                }

                Assert.True(close.IsFocused, $"focused: {dialog.FocusManager?.GetFocusedElement()}");
                gate.SetResult();
                tab.Session.Runner.StartGate = Task.CompletedTask;

                await driver.WaitForAsync(
                    () => !viewModel.IsLoading
                        && viewModel.CurrentCommits.Count > 0
                        && viewModel.DiffLines is { Count: > 0 });
                Assert.True(close.IsFocused, $"focused: {dialog.FocusManager?.GetFocusedElement()}");
                var currentList = List(ViewOf(dialog), "CurrentCommitsList");
                Assert.Equal(-1, currentList.SelectedIndex);

                WindowDriver.Press(dialog, PhysicalKey.Enter);

                await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
                Assert.Null(await shown);
                Assert.Equal(mainSha, tab.CommitDetails.SelectedCommit?.Sha);
                Assert.Empty(viewModel.CurrentCommits);
            }
            finally
            {
                tab.Session.Runner.StartGate = Task.CompletedTask;
                gate.TrySetResult();
                if (dialog.IsVisible)
                {
                    dialog.Close();
                }
            }
        });
    }

    [Fact]
    public async Task DoubleClickOnAFolderRow_ExpandsAndCollapsesIt()
    {
        using var repo = CreateRepo(withFolder: true);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            var view = ViewOf(dialog);
            var filesList = List(view, "FilesList");
            var folder = viewModel.FileRows!.Cast<ITreeRow>().OfType<FileFolderRow>().Single(row => row.FolderKey == "dir");
            Assert.True(folder.IsExpanded);

            var container = await WaitForFolderContainerAsync(driver, filesList, folder);
            ClickApart(container, MouseButton.Left, times: 2);
            await driver.WaitForAsync(() => !folder.IsExpanded);
            Assert.Same(folder, viewModel.SelectedFileRow);
            Assert.DoesNotContain(
                viewModel.FileRows!.Cast<ITreeRow>().OfType<CommitFileRow>(),
                row => row.File.Path == "dir/inside.txt");

            container = await WaitForFolderContainerAsync(driver, filesList, folder);
            ClickApart(container, MouseButton.Left, times: 2);
            await driver.WaitForAsync(() => folder.IsExpanded);
            Assert.Same(folder, viewModel.SelectedFileRow);
            Assert.Contains(
                viewModel.FileRows!.Cast<ITreeRow>().OfType<CommitFileRow>(),
                row => row.File.Path == "dir/inside.txt");

            WindowDriver.Press(dialog, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await flow;
        });
    }

    [Fact]
    public async Task BranchMenus_UseCompareWithHead_AndAllowComparingTheCachedCurrentBranch()
    {
        using var repo = CreateRepo();
        var mainSha = repo.Run("rev-parse", "main").StandardOutput.Trim();
        repo.Run("update-ref", "refs/remotes/origin/main", mainSha);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            driver.ViewModel.SidebarBranchesExpanded = true;
            driver.ViewModel.SidebarRemotesExpanded = true;
            await driver.WaitForAsync(
                () => tab.Branches.Cast<ITreeRow>().OfType<BranchItem>().Any(branch => branch.Name == "main")
                    && tab.RemoteBranches.Cast<ITreeRow>().OfType<SidebarRefItem>().Any(item => item.Name == "origin/main"));
            tab.SetRefreshMode(RefreshMode.Paused);
            repo.Run("switch", "--quiet", "feature");
            await driver.WaitForAsync(() => BranchRow(driver, "main") is { Bounds.Width: > 0 });
            var branchRow = BranchRow(driver, "main")!;
            branchRow.RaiseEvent(new ContextRequestedEventArgs());
            await driver.WaitForAsync(() => CompareWithHeadItem(driver) is not null);
            var localCompare = CompareWithHeadItem(driver)!;
            Assert.Equal("Compare with HEAD", localCompare.Header);
            Assert.True(localCompare.IsEffectivelyEnabled);
            Assert.DoesNotContain(
                driver.Window.GetVisualDescendants().OfType<MenuItem>(),
                item => item.Header is string header && header.StartsWith("Compare with main", StringComparison.Ordinal));
            WindowDriver.Press(driver.Window, PhysicalKey.Escape);
            await driver.WaitForAsync(() => CompareWithHeadItem(driver) is null);

            await driver.WaitForAsync(() => RemoteRow(driver, "origin/main") is { Bounds.Width: > 0 });
            var remoteRow = RemoteRow(driver, "origin/main")!;
            remoteRow.RaiseEvent(new ContextRequestedEventArgs());
            await driver.WaitForAsync(() => CompareWithHeadItem(driver) is not null);
            var remoteCompare = CompareWithHeadItem(driver)!;
            Assert.Equal("Compare with HEAD", remoteCompare.Header);
            Assert.True(remoteCompare.IsEffectivelyEnabled);
            WindowDriver.Press(driver.Window, PhysicalKey.Escape);
            await driver.WaitForAsync(() => CompareWithHeadItem(driver) is null);
        });
    }

    [Fact]
    public async Task RemoteBranchMenu_BranchActionsFollowHeadState()
    {
        using var repo = CreateRepo();
        var mainSha = repo.Run("rev-parse", "main").StandardOutput.Trim();
        repo.Run("update-ref", "refs/remotes/origin/main", mainSha);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            driver.ViewModel.SidebarRemotesExpanded = true;
            await driver.WaitForAsync(
                () => tab.RemoteBranches.Cast<ITreeRow>().OfType<SidebarRefItem>().Any(item => item.Name == "origin/main")
                    && RemoteRow(driver, "origin/main") is { Bounds.Width: > 0 });
            tab.SetRefreshMode(RefreshMode.Paused);

            await OpenRemoteBranchMenuAsync(driver);
            Assert.True(RemoteAction(driver, "Pull into current...")!.IsEffectivelyEnabled);
            Assert.True(RemoteAction(driver, "Rebase main onto this branch...")!.IsEffectivelyEnabled);
            Assert.True(RemoteAction(driver, "Reset main to this")!.IsEffectivelyEnabled);
            WindowDriver.Press(driver.Window, PhysicalKey.Escape);
            await driver.WaitForAsync(() => RemoteAction(driver, "Pull into current...") is null);

            repo.Run("checkout", "--quiet", "--detach");
            await tab.RefreshStatusAsync();
            await OpenRemoteBranchMenuAsync(driver);
            Assert.False(RemoteAction(driver, "Pull into current...")!.IsEffectivelyEnabled);
            Assert.False(RemoteAction(driver, "Rebase HEAD onto this branch...")!.IsEffectivelyEnabled);
            Assert.False(RemoteAction(driver, "Reset HEAD to this")!.IsEffectivelyEnabled);
            WindowDriver.Press(driver.Window, PhysicalKey.Escape);
            await driver.WaitForAsync(() => RemoteAction(driver, "Pull into current...") is null);
        });
    }

    private static async Task OpenRemoteBranchMenuAsync(WindowDriver driver)
    {
        RemoteRow(driver, "origin/main")!.RaiseEvent(new ContextRequestedEventArgs());
        await driver.WaitForAsync(() => RemoteAction(driver, "Pull into current...") is not null);
    }

    private static MenuItem? RemoteAction(WindowDriver driver, string header) =>
        driver.Window.GetVisualDescendants().OfType<MenuItem>().SingleOrDefault(item => Equals(item.Header, header));

    // A click at another place ends the click count, so the two clicks of a double-click start fresh.
    private static void ClickApart(Control control, MouseButton button, int times)
    {
        var window = WindowDriver.WindowOf(control);
        window.MouseDown(default, MouseButton.Middle);
        window.MouseUp(default, MouseButton.Middle);
        WindowDriver.Click(control, button, times);
    }

    private static Button? BranchRow(WindowDriver driver, string name) =>
        driver.Window.GetVisualDescendants().OfType<Button>().SingleOrDefault(button =>
            button.Classes.Contains("it") && button.DataContext is BranchItem { Name: var value } && value == name);

    private static Border? RemoteRow(WindowDriver driver, string name) =>
        driver.Window.GetVisualDescendants().OfType<Border>().SingleOrDefault(border =>
            border.Classes.Contains("treeRow") && border.DataContext is SidebarRefItem { Name: var value } && value == name);

    private static MenuItem? CompareWithHeadItem(WindowDriver driver) =>
        driver.Window.GetVisualDescendants().OfType<MenuItem>().SingleOrDefault(item => Equals(item.Header, "Compare with HEAD"));

    private static async Task<ListBoxItem> WaitForFolderContainerAsync(
        WindowDriver driver,
        ListBox filesList,
        FileFolderRow folder)
    {
        await driver.WaitForAsync(() => filesList.GetRealizedContainers()
            .OfType<ListBoxItem>()
            .Any(container => ReferenceEquals(container.DataContext, folder)));
        return filesList.GetRealizedContainers()
            .OfType<ListBoxItem>()
            .Single(container => ReferenceEquals(container.DataContext, folder));
    }

    private static TempRepo CreateRepo(bool withFolder = false) =>
        RepoStart.Create($"branch-compare:{withFolder}", repo =>
        {
            repo.WriteFile("base.txt", "base\n");
            repo.Commit("Base");
            repo.Run("switch", "--quiet", "-c", "feature");
            repo.WriteFile("feature.txt", "feature one\n");
            repo.Commit("Feature one");
            repo.WriteFile("feature.txt", "feature two\n");
            repo.WriteFile("other.txt", "other content\n");
            if (withFolder)
            {
                repo.WriteFile("dir/inside.txt", "inside\n");
            }

            repo.Commit("Feature two");
            repo.Run("switch", "--quiet", "main");
            repo.WriteFile("main.txt", "main\n");
            repo.Commit("Main one");
        });

    private static async Task<(BranchCompareDialog Dialog, BranchCompareViewModel ViewModel, Task Flow)> OpenCompareAsync(
        WindowDriver driver,
        RepoTabViewModel tab)
    {
        var flow = driver.ViewModel.BranchCompare.CompareLocalBranchAsync(tab, "feature");
        var dialog = await driver.WaitForDialogAsync<BranchCompareDialog>();
        var viewModel = Assert.IsType<BranchCompareViewModel>(ViewOf(dialog).DataContext);
        return (dialog, viewModel, flow);
    }

    private static async Task WaitForLoadedAsync(WindowDriver driver, BranchCompareViewModel viewModel)
    {
        await driver.WaitForAsync(
            () => !viewModel.IsLoading
                && viewModel.CurrentCommits.Count > 0
                && viewModel.SelectedCommits.Count > 0
                && viewModel.FileRows is { Count: > 0 }
                && viewModel.DiffLines is { Count: > 0 },
            () => $"loading {viewModel.IsLoading}, {viewModel.CurrentCommits.Count}/{viewModel.SelectedCommits.Count} commits, "
                + $"diff {viewModel.DiffLines?.Count.ToString() ?? "null"}");
    }

    private static async Task<IReadOnlyList<ListBoxItem>> WaitForFileRowsAsync(WindowDriver driver, ListBox filesList)
    {
        await driver.WaitForAsync(() => filesList.GetRealizedContainers().Count() == 2);
        return filesList.GetRealizedContainers().OfType<ListBoxItem>().ToList();
    }

    private static BranchCompareView ViewOf(BranchCompareDialog dialog) =>
        dialog.GetVisualDescendants().OfType<BranchCompareView>().Single();

    private static ListBox List(BranchCompareView view, string name) =>
        view.FindControl<ListBox>(name)
        ?? throw new InvalidOperationException($"No list '{name}'.");
}
