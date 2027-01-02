using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.Views;
using Woodpile.Git.Model;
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
            Assert.False(viewModel.IsPreviewingCommit);
            Assert.Equal("Changed files", viewModel.FilesTitle);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Click to preview. Double-click to open in History.");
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
    public async Task ConflictingBranches_WarnInCompareAndInConfirmMerge()
    {
        using var repo = CreateRepo();
        repo.WriteFile("feature.txt", "main side\n");
        repo.Commit("Main two");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await driver.WaitForAsync(() => viewModel.HasConflicts);
            var warning = dialog.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "1 file would conflict on merge");
            Assert.Equal("feature.txt", ToolTip.GetTip(warning));
            dialog.Width = dialog.MinWidth;
            await driver.WaitForAsync(() => warning.IsEffectivelyVisible && warning.Bounds.Width > 0);
            WindowDriver.Press(dialog, PhysicalKey.Escape);
            await flow;

            var merge = driver.ViewModel.Merge.ConfirmAndMergeAsync(tab, "feature");
            var confirm = await driver.WaitForDialogAsync<MergeDialog>();
            await driver.WaitForAsync(() => confirm.GetVisualDescendants().OfType<TextBlock>()
                .Any(text => text.Text == "Merging may conflict in 1 file: feature.txt" && text.IsEffectivelyVisible && text.Bounds.Width > 0));
            WindowDriver.Press(confirm, PhysicalKey.Escape);
            await merge;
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
    public async Task ClickingACommit_PreviewsItsChanges_AndShowBranchChangesReturnsToTheBranch()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var selectedBefore = tab.CommitDetails.SelectedCommit?.Sha;
            var featureOne = repo.Run("rev-parse", "feature~1").StandardOutput.Trim();
            var featureOneShort = featureOne[..7];
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            var view = ViewOf(dialog);
            var selectedList = List(view, "SelectedCommitsList");
            await driver.WaitForAsync(() => selectedList.GetRealizedContainers()
                .OfType<ListBoxItem>()
                .Any(item => item.DataContext is BranchCompareCommitItem { Subject: "Feature one" }));
            var row = selectedList.GetRealizedContainers()
                .OfType<ListBoxItem>()
                .Single(item => item.DataContext is BranchCompareCommitItem { Subject: "Feature one" });

            WindowDriver.Click(row);

            await driver.WaitForAsync(
                () => viewModel.IsPreviewingCommit
                    && viewModel.FilesTitle == $"Changes in {featureOneShort}"
                    && viewModel.ChangedFiles.Count == 1
                    && viewModel.DiffHeader == "feature.txt"
                    && viewModel.DiffLines?.Any(line => line.Kind == DiffLineKind.Added && line.Text == "feature one") == true,
                () => $"preview: {viewModel.IsPreviewingCommit}, title: {viewModel.FilesTitle}, "
                    + $"files: {string.Join(',', viewModel.ChangedFiles.Select(file => file.Path))}");
            Assert.True(dialog.IsVisible);
            Assert.False(flow.IsCompleted);
            Assert.Equal(selectedBefore, tab.CommitDetails.SelectedCommit?.Sha);
            Assert.Equal($"{featureOneShort} Feature one", viewModel.FilesTitleTooltip);
            Assert.Equal("1 file", viewModel.FileCountText);
            Assert.DoesNotContain(viewModel.ChangedFiles, file => file.Path == "other.txt");
            Assert.True(selectedList.IsKeyboardFocusWithin, $"focused: {dialog.FocusManager?.GetFocusedElement()}");
            var filesTitle = dialog.GetVisualDescendants().OfType<TextBlock>()
                .Single(text => text.Text == viewModel.FilesTitle);
            Assert.Equal(viewModel.FilesTitleTooltip, ToolTip.GetTip(filesTitle));
            Assert.Equal($"{featureOneShort} Feature one", viewModel.FilesTitleTooltip);

            WindowDriver.Click(row, MouseButton.Right);
            await driver.WaitForAsync(() => FindMenuItem(dialog, "Show branch changes") is { Bounds.Width: > 0 });
            Assert.NotNull(FindMenuItem(dialog, "Open in History"));
            Assert.NotNull(FindMenuItem(dialog, "Copy SHA"));
            await ClickMenuItemAsync(driver, dialog, "Show branch changes");

            await driver.WaitForAsync(
                () => !viewModel.IsPreviewingCommit
                    && viewModel.FilesTitle == "Changed files"
                    && viewModel.ChangedFiles.Count == 2
                    && viewModel.DiffHeader == "feature.txt"
                    && viewModel.DiffLines?.Any(line => line.Kind == DiffLineKind.Added && line.Text == "feature two") == true,
                () => $"title: {viewModel.FilesTitle}, files: {string.Join(',', viewModel.ChangedFiles.Select(file => file.Path))}, "
                    + $"diff: {viewModel.DiffHeader}");
            Assert.True(dialog.IsVisible);
            Assert.False(flow.IsCompleted);
            Assert.Same(row.DataContext, selectedList.SelectedItem);
            Assert.Equal(selectedBefore, tab.CommitDetails.SelectedCommit?.Sha);
            Assert.Equal("Changed files", ToolTip.GetTip(
                dialog.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Changed files")));
            await driver.WaitForAsync(() => selectedList.IsKeyboardFocusWithin,
                () => $"focused: {dialog.FocusManager?.GetFocusedElement()}");

            WindowDriver.Press(dialog, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await flow;
        });
    }

    [Fact]
    public async Task CommitRow_LeavesRoomForTheFocusFrame()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            var currentList = List(ViewOf(dialog), "CurrentCommitsList");
            await driver.WaitForAsync(() => currentList.GetRealizedContainers().Any(item => item.Bounds.Height > 0));
            var row = currentList.GetRealizedContainers().OfType<ListBoxItem>().First();

            // The frame is drawn inside the row: 2 px outer and 1 px inner line.
            const double frame = 3;
            var texts = row.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).ToList();
            var top = texts.Min(block => block.TranslatePoint(default, row)!.Value.Y);
            var bottom = texts.Max(block => block.TranslatePoint(new Point(0, block.Bounds.Height), row)!.Value.Y);

            Assert.True(top >= frame, $"top gap: {top}");
            Assert.True(row.Bounds.Height - bottom >= frame, $"bottom gap: {row.Bounds.Height - bottom}");
            Assert.Equal(top, row.Bounds.Height - bottom, 1.0);

            WindowDriver.Press(dialog, PhysicalKey.Escape);
            await flow;
        });
    }

    [Fact]
    public async Task ClickingTheInitiallySelectedCommit_PreviewsIt()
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
            Assert.False(viewModel.IsPreviewingCommit);
            var row = currentList.GetRealizedContainers()
                .OfType<ListBoxItem>()
                .Single(item => item.DataContext is BranchCompareCommitItem { Subject: "Main one" });

            WindowDriver.Click(row);

            await driver.WaitForAsync(
                () => viewModel.IsPreviewingCommit
                    && viewModel.FilesTitle == $"Changes in {mainSha[..7]}"
                    && viewModel.ChangedFiles.Count == 1
                    && viewModel.DiffHeader == "main.txt"
                    && viewModel.DiffLines?.Any(line => line.Kind == DiffLineKind.Added && line.Text == "main") == true);
            Assert.True(dialog.IsVisible);
            Assert.False(flow.IsCompleted);
            Assert.True(currentList.IsKeyboardFocusWithin, $"focused: {dialog.FocusManager?.GetFocusedElement()}");

            WindowDriver.Press(dialog, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await flow;
        });
    }

    [Fact]
    public async Task DoubleClickOnACommit_ClosesTheDialogAndOpensThatCommitInHistory()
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

            DoubleClickAndClose(row);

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

    [Fact]
    public async Task SpaceOnACommit_DoesNotOpenHistory_AndArrowsUpdateThePreview()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var featureOne = repo.Run("rev-parse", "feature~1").StandardOutput.Trim();
            var featureTwo = repo.Run("rev-parse", "feature").StandardOutput.Trim();
            var selectedBefore = tab.CommitDetails.SelectedCommit?.Sha;
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            var view = ViewOf(dialog);
            var currentList = List(view, "CurrentCommitsList");
            var selectedList = List(view, "SelectedCommitsList");
            await driver.WaitForAsync(() => currentList.IsKeyboardFocusWithin && currentList.SelectedIndex == 0);

            WindowDriver.Press(dialog, PhysicalKey.Space);

            await driver.WaitForAsync(() => viewModel.IsPreviewingCommit && viewModel.ChangedFiles.Count == 1);
            Assert.True(dialog.IsVisible);
            Assert.False(flow.IsCompleted);
            Assert.Equal(selectedBefore, tab.CommitDetails.SelectedCommit?.Sha);
            Assert.Equal("main.txt", viewModel.DiffHeader);

            var featureTwoRow = await WaitForCommitRowAsync(driver, selectedList, "Feature two");
            WindowDriver.Click(featureTwoRow);
            await driver.WaitForAsync(
                () => viewModel.IsPreviewingCommit
                    && viewModel.FilesTitle == $"Changes in {featureTwo[..7]}"
                    && viewModel.DiffHeader == "feature.txt"
                    && viewModel.DiffLines?.Any(line => line.Text == "feature two") == true);
            Assert.True(selectedList.IsKeyboardFocusWithin, $"focused: {dialog.FocusManager?.GetFocusedElement()}");

            WindowDriver.Press(dialog, PhysicalKey.ArrowDown);
            await driver.WaitForAsync(
                () => selectedList.SelectedItem is BranchCompareCommitItem { Subject: "Feature one" }
                    && viewModel.FilesTitle == $"Changes in {featureOne[..7]}"
                    && viewModel.ChangedFiles.Count == 1
                    && viewModel.DiffLines?.Any(line => line.Kind == DiffLineKind.Added && line.Text == "feature one") == true);

            WindowDriver.Press(dialog, PhysicalKey.Home);
            await driver.WaitForAsync(
                () => selectedList.SelectedItem is BranchCompareCommitItem { Subject: "Feature two" }
                    && viewModel.FilesTitle == $"Changes in {featureTwo[..7]}"
                    && viewModel.ChangedFiles.Count == 2);

            WindowDriver.Press(dialog, PhysicalKey.End);
            await driver.WaitForAsync(
                () => selectedList.SelectedItem is BranchCompareCommitItem { Subject: "Feature one" }
                    && viewModel.FilesTitle == $"Changes in {featureOne[..7]}");
            Assert.Equal(selectedBefore, tab.CommitDetails.SelectedCommit?.Sha);
            Assert.True(dialog.IsVisible);

            WindowDriver.Press(dialog, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await flow;
        });
    }

    [Fact]
    public async Task PageAndArrowKeys_UpdateThePreview()
    {
        using var repo = RepoStart.Create("branch-compare:many", r =>
        {
            r.WriteFile("base.txt", "base\n");
            r.Commit("Base");
            r.Run("switch", "--quiet", "-c", "feature");
            for (var number = 1; number <= 12; number++)
            {
                r.WriteFile("feature.txt", $"line {number}\n");
                r.Commit($"Feature {number}");
            }

            r.Run("switch", "--quiet", "main");
            r.WriteFile("main.txt", "main\n");
            r.Commit("Main one");
        });
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            var selectedList = List(ViewOf(dialog), "SelectedCommitsList");
            var row = await WaitForCommitRowAsync(driver, selectedList, "Feature 12");
            WindowDriver.Click(row);
            await driver.WaitForAsync(
                () => selectedList.ItemCount == 12
                    && viewModel.IsPreviewingCommit
                    && viewModel.DiffLines?.Any(line => line.Text == "line 12") == true);
            Assert.True(selectedList.IsKeyboardFocusWithin);

            WindowDriver.Press(dialog, PhysicalKey.ArrowDown);
            await driver.WaitForAsync(
                () => SelectedSubject(selectedList) == "Feature 11"
                    && viewModel.DiffLines?.Any(line => line.Text == "line 11") == true);

            var beforePageDown = selectedList.SelectedIndex;
            WindowDriver.Press(dialog, PhysicalKey.PageDown);
            await driver.WaitForAsync(
                () => selectedList.SelectedIndex > beforePageDown
                    && PreviewMatchesSelected(viewModel, selectedList));
            var afterPageDown = selectedList.SelectedIndex;

            WindowDriver.Press(dialog, PhysicalKey.PageUp);
            await driver.WaitForAsync(
                () => selectedList.SelectedIndex < afterPageDown
                    && PreviewMatchesSelected(viewModel, selectedList));

            WindowDriver.Press(dialog, PhysicalKey.Home);
            await driver.WaitForAsync(
                () => selectedList.SelectedIndex == 0
                    && SelectedSubject(selectedList) == "Feature 12"
                    && viewModel.DiffLines?.Any(line => line.Text == "line 12") == true);

            WindowDriver.Press(dialog, PhysicalKey.End);
            await driver.WaitForAsync(
                () => selectedList.SelectedIndex == 11
                    && SelectedSubject(selectedList) == "Feature 1"
                    && viewModel.DiffLines?.Any(line => line.Text == "line 1") == true);
            Assert.True(dialog.IsVisible);
            Assert.False(flow.IsCompleted);

            WindowDriver.Press(dialog, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await flow;
        });
    }

    private static string? SelectedSubject(ListBox list) =>
        (list.SelectedItem as BranchCompareCommitItem)?.Subject;

    private static bool PreviewMatchesSelected(BranchCompareViewModel viewModel, ListBox list) =>
        list.SelectedItem is BranchCompareCommitItem commit
        && viewModel.IsPreviewingCommit
        && viewModel.FilesTitle == $"Changes in {commit.ShortSha}";

    [Fact]
    public async Task ContextMenu_OpensByKeyboardAndPointer_EscapesOnlyTheMenu_AndCopiesSha()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var featureTwo = repo.Run("rev-parse", "feature").StandardOutput.Trim();
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            var view = ViewOf(dialog);
            var currentList = List(view, "CurrentCommitsList");
            var selectedList = List(view, "SelectedCommitsList");
            await driver.WaitForAsync(() => currentList.IsKeyboardFocusWithin && currentList.SelectedIndex == 0);

            WindowDriver.Press(dialog, PhysicalKey.F10, RawInputModifiers.Shift);
            await driver.WaitForAsync(() => FindMenuItem(dialog, "Open in History") is { Bounds.Width: > 0 });
            Assert.Equal(["Open in History", "Copy SHA"], MenuHeaders(dialog));

            await PressMenuItemKeyAsync(driver, dialog, "Copy SHA", PhysicalKey.Escape);
            await driver.WaitForAsync(() => MenuItems(dialog).Count == 0);
            Assert.True(dialog.IsVisible);
            Assert.False(viewModel.IsPreviewingCommit);
            Assert.False(flow.IsCompleted);

            WindowDriver.Press(dialog, PhysicalKey.ContextMenu);
            await driver.WaitForAsync(() => FindMenuItem(dialog, "Open in History") is { Bounds.Width: > 0 });
            Assert.Equal(["Open in History", "Copy SHA"], MenuHeaders(dialog));
            await PressMenuItemKeyAsync(driver, dialog, "Copy SHA", PhysicalKey.Escape);
            await driver.WaitForAsync(() => MenuItems(dialog).Count == 0);
            Assert.True(dialog.IsVisible);

            var featureTwoRow = await WaitForCommitRowAsync(driver, selectedList, "Feature two");
            WindowDriver.Click(featureTwoRow, MouseButton.Right);
            await driver.WaitForAsync(() => FindMenuItem(dialog, "Show branch changes") is { Bounds.Width: > 0 });
            Assert.Same(featureTwoRow.DataContext, selectedList.SelectedItem);
            Assert.Null(currentList.SelectedItem);
            Assert.True(viewModel.IsPreviewingCommit);
            Assert.Equal($"Changes in {featureTwo[..7]}", viewModel.FilesTitle);
            Assert.Equal(["Open in History", "Copy SHA", "Show branch changes"], MenuHeaders(dialog));
            await PressMenuItemKeyAsync(driver, dialog, "Copy SHA", PhysicalKey.Escape);
            await driver.WaitForAsync(() => MenuItems(dialog).Count == 0);

            WindowDriver.Click(featureTwoRow);
            await driver.WaitForAsync(() => selectedList.IsKeyboardFocusWithin);
            WindowDriver.Press(dialog, PhysicalKey.F10, RawInputModifiers.Shift);
            var copyItem = await WaitForMenuItemAsync(driver, dialog, "Copy SHA");
            await MoveMenuFocusAsync(driver, copyItem, PhysicalKey.ArrowDown);
            await PressTopLevelKeyAsync(driver, copyItem, PhysicalKey.Enter);
            await driver.WaitForAsync(() => MenuItems(dialog).Count == 0);
            await WaitForClipboardTextAsync(TopLevel.GetTopLevel(dialog), featureTwo);
            Assert.True(dialog.IsVisible);
            Assert.True(viewModel.IsPreviewingCommit);
            Assert.Same(featureTwoRow.DataContext, selectedList.SelectedItem);
            Assert.Equal($"Changes in {featureTwo[..7]}", viewModel.FilesTitle);
            Assert.False(flow.IsCompleted);

            WindowDriver.ClickAt(
                currentList,
                () => new Point(currentList.Bounds.Width / 2, currentList.Bounds.Height - 4),
                MouseButton.Right);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Empty(MenuItems(dialog));

            WindowDriver.Press(dialog, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await flow;
        });
    }

    [Fact]
    public async Task EmptyCommitPreview_ShowsTheHintAndClearsTheFileList()
    {
        using var repo = RepoStart.Create("branch-compare:empty", r =>
        {
            r.WriteFile("base.txt", "base\n");
            r.Commit("Base");
            r.Run("switch", "--quiet", "-c", "feature");
            r.WriteFile("feature.txt", "feature\n");
            r.Commit("Feature");
            r.Run("commit", "--quiet", "--allow-empty", "-m", "Empty commit");
            r.Run("switch", "--quiet", "main");
            r.WriteFile("main.txt", "main\n");
            r.Commit("Main one");
        });
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            var view = ViewOf(dialog);
            var selectedList = List(view, "SelectedCommitsList");
            var filesList = List(view, "FilesList");
            var row = await WaitForCommitRowAsync(driver, selectedList, "Empty commit");

            WindowDriver.Click(row);

            await driver.WaitForAsync(
                () => viewModel.IsPreviewingCommit
                    && viewModel.FilesEmptyText == "No file changes in this commit."
                    && viewModel.DiffPlaceholderText == "No file changes in this commit."
                    && viewModel.FileRows is null);
            await driver.WaitForAsync(() => filesList.ItemCount == 0 && !filesList.GetRealizedContainers().Any());
            Assert.Equal("0 files", viewModel.FileCountText);
            Assert.Equal($"Changes in {repo.Run("rev-parse", "feature").StandardOutput.Trim()[..7]}", viewModel.FilesTitle);
            Assert.True(dialog.IsVisible);
            Assert.False(flow.IsCompleted);

            WindowDriver.Press(dialog, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await flow;
        });
    }

    [Fact]
    public async Task OpenInHistoryFromTheContextMenu_ClosesTheDialogAndOpensThatCommit()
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
            var row = await WaitForCommitRowAsync(driver, currentList, "Main one");

            WindowDriver.Click(row, MouseButton.Right);
            await driver.WaitForAsync(() => FindMenuItem(dialog, "Open in History") is { Bounds.Width: > 0 });
            Assert.False(viewModel.IsPreviewingCommit);
            await ClickMenuItemAsync(driver, dialog, "Open in History");

            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            await flow;
            await driver.WaitForAsync(
                () => tab.CommitDetails.SelectedCommit?.Sha == mainSha,
                () => $"selected: {tab.CommitDetails.SelectedCommit?.Subject ?? "none"}");
            Assert.Equal("Main one", tab.CommitDetails.SelectedCommit?.Subject);
        });
    }

    [Fact]
    public async Task EscapeWhilePreviewLoads_ClosesAndIgnoresTheLateResult()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            var view = ViewOf(dialog);
            var selectedList = List(view, "SelectedCommitsList");
            var row = await WaitForCommitRowAsync(driver, selectedList, "Feature one");
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.Session.Runner.StartGate = gate.Task;
            try
            {
                WindowDriver.Click(row);
                await driver.WaitForAsync(() => viewModel.IsPreviewingCommit && viewModel.FilesEmptyText == "Loading files...");

                WindowDriver.Press(dialog, PhysicalKey.Escape);

                await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
                await flow;
                Assert.False(viewModel.IsPreviewingCommit);
                Assert.Empty(viewModel.CurrentCommits);
                Assert.Empty(viewModel.SelectedCommits);
                Assert.Empty(viewModel.ChangedFiles);
                Assert.Null(viewModel.FileRows);
                Assert.Null(viewModel.SelectedFileRow);
                Assert.Null(viewModel.DiffLines);
                Assert.False(viewModel.HasDiffPlaceholder);
            }
            finally
            {
                tab.Session.Runner.StartGate = Task.CompletedTask;
                gate.TrySetResult();
            }
        });
    }

    // The double-click closes and disposes the dialog on the second press, so stop before any later mouse call.
    private static void DoubleClickAndClose(Control control)
    {
        var window = WindowDriver.WindowOf(control);
        var point = WindowDriver.CenterOf(control);
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        if (!window.IsVisible)
        {
            return;
        }

        window.MouseUp(point, MouseButton.Left);
        window.MouseDown(point, MouseButton.Left);
        if (!window.IsVisible)
        {
            return;
        }

        window.MouseUp(point, MouseButton.Left);
    }

    private static async Task<ListBoxItem> WaitForCommitRowAsync(
        WindowDriver driver,
        ListBox list,
        string subject)
    {
        await driver.WaitForAsync(() => list.GetRealizedContainers()
            .OfType<ListBoxItem>()
            .Any(item => item.DataContext is BranchCompareCommitItem itemCommit && itemCommit.Subject == subject));
        return list.GetRealizedContainers()
            .OfType<ListBoxItem>()
            .Single(item => item.DataContext is BranchCompareCommitItem itemCommit && itemCommit.Subject == subject);
    }

    private static IReadOnlyList<MenuItem> MenuItems(BranchCompareDialog dialog) =>
        dialog.GetVisualDescendants().OfType<MenuItem>().Where(item => item.Header is string).ToList();

    private static MenuItem? FindMenuItem(BranchCompareDialog dialog, string header) =>
        MenuItems(dialog).SingleOrDefault(item => Equals(item.Header, header));

    private static string[] MenuHeaders(BranchCompareDialog dialog) =>
        MenuItems(dialog).Select(item => (string)item.Header!).ToArray();

    private static async Task<MenuItem> WaitForMenuItemAsync(
        WindowDriver driver,
        BranchCompareDialog dialog,
        string header)
    {
        await driver.WaitForAsync(() => FindMenuItem(dialog, header) is { Bounds.Width: > 0 });
        return FindMenuItem(dialog, header)!;
    }

    private static async Task ClickMenuItemAsync(WindowDriver driver, BranchCompareDialog dialog, string header)
    {
        var item = await WaitForMenuItemAsync(driver, dialog, header);
        var window = WindowDriver.WindowOf(item);
        var point = WindowDriver.CenterOf(item);
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        if (!window.IsVisible)
        {
            return;
        }

        window.MouseUp(point, MouseButton.Left);
        if (window.IsVisible)
        {
            window.MouseMove(default);
        }
    }

    private static async Task MoveMenuFocusAsync(WindowDriver driver, MenuItem item, PhysicalKey key)
    {
        for (var step = 0; step < 6 && !item.IsFocused; step++)
        {
            await PressTopLevelKeyAsync(driver, item, key);
        }

        await driver.WaitForAsync(() => item.IsFocused);
    }

    private static async Task PressMenuItemKeyAsync(
        WindowDriver driver,
        BranchCompareDialog dialog,
        string menuItemHeader,
        PhysicalKey key)
    {
        var item = await WaitForMenuItemAsync(driver, dialog, menuItemHeader);
        await PressTopLevelKeyAsync(driver, item, key);
    }

    private static async Task PressTopLevelKeyAsync(WindowDriver driver, MenuItem item, PhysicalKey key)
    {
        TopLevel? target = null;
        await driver.WaitForAsync(() => (target = TopLevel.GetTopLevel(item)) is not null);
        var top = target!;
        top.KeyPressQwerty(key, RawInputModifiers.None);
        if (!top.IsVisible)
        {
            return;
        }

        top.KeyReleaseQwerty(key, RawInputModifiers.None);
    }

    private static async Task WaitForClipboardTextAsync(TopLevel? topLevel, string expected)
    {
        var clipboard = topLevel?.Clipboard
            ?? throw new InvalidOperationException("The headless app has no clipboard.");
        var watch = Stopwatch.StartNew();
        while (true)
        {
            if (await clipboard.TryGetTextAsync() == expected)
            {
                return;
            }

            if (watch.Elapsed > TimeSpan.FromSeconds(10))
            {
                Assert.Fail($"The clipboard does not hold '{expected}'.");
            }

            await Task.Yield();
        }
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
    public async Task ClickOnAFolderChevron_CollapsesTheFolder()
    {
        using var repo = CreateRepo(withFolder: true);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var (dialog, viewModel, flow) = await OpenCompareAsync(driver, tab);
            await WaitForLoadedAsync(driver, viewModel);
            var filesList = List(ViewOf(dialog), "FilesList");
            var folder = viewModel.FileRows!.Cast<ITreeRow>().OfType<FileFolderRow>().Single(row => row.FolderKey == "dir");

            var container = await WaitForFolderContainerAsync(driver, filesList, folder);
            WindowDriver.Click(container.GetVisualDescendants().OfType<TreeChevron>().Single());
            await driver.WaitForAsync(() => !folder.IsExpanded);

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
                + $"diff {viewModel.DiffLines?.Count.ToString(CultureInfo.InvariantCulture) ?? "null"}");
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
