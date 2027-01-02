using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Platform.Shell;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ChangesWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Space_StagesTheFile_AndMovesTheFocusToTheNextFile()
    {
        using var repo = CreateRepoWithChanges();
        await app.RunAsync(async driver =>
        {
            await OpenChangesAsync(driver, repo);
            WindowDriver.Click(UnstagedRow(driver, "b.txt"));

            driver.Press(PhysicalKey.Space);

            await driver.WaitForAsync(
                () => FocusedFile(driver) is { IsStaged: false, Path: "c.txt" },
                () => $"the focus is on {FocusedFile(driver)?.Path ?? FocusedElement(driver)}");
            Assert.Equal("b.txt", StagedFiles(repo));
        });
    }

    [Fact]
    public async Task DiscardDialog_HasTheFocusOnCancel_AndEnterKeepsTheFile()
    {
        using var repo = CreateRepoWithChanges();
        await app.RunAsync(async driver =>
        {
            await OpenChangesAsync(driver, repo);
            WindowDriver.Click(UnstagedRow(driver, "a.txt"));
            driver.Press(PhysicalKey.Delete);
            var dialog = await driver.WaitForDialogAsync<ConfirmDialog>();
            Assert.Equal("Discard changes", dialog.Title);
            var texts = dialog.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text ?? string.Empty).ToList();
            Assert.Contains(texts, text => text.Contains("Woodpile keeps a backup in Actions > Backups.", StringComparison.Ordinal));
            Assert.DoesNotContain(texts, text => text.Contains("cannot be undone", StringComparison.Ordinal));
            Assert.Equal("Cancel", (dialog.FocusManager!.GetFocusedElement() as Button)?.Content);

            WindowDriver.Press(dialog, PhysicalKey.Enter);
            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);

            // The commands of a repository run one after another. When this one is done, a discard is done too.
            WindowDriver.Click(UnstagedRow(driver, "b.txt"));
            driver.Press(PhysicalKey.Space);
            await driver.WaitForAsync(() => driver.Tab.StagedChanges.Any(file => file.Path == "b.txt"));
            Assert.Equal("changed", File.ReadAllText(Path.Combine(repo.RepoPath, "a.txt")));
        });
    }

    [Theory]
    [InlineData("a.txt")]
    [InlineData("new.txt")]
    public async Task DiscardDialog_SaysThatTheFileChangedAfterItWasShown_AndHasTheFocusOnCancel(string path)
    {
        using var repo = CreateRepoWithChanges();
        repo.WriteFile("new.txt", "changed");
        await app.RunAsync(async driver =>
        {
            await OpenChangesAsync(driver, repo, files: 4);
            WindowDriver.Click(UnstagedRow(driver, path));
            await driver.WaitForAsync(() => driver.Tab.ChangesDiffHeader == path && Shows("changed"));
            // No refresh comes before the key.
            driver.Tab.SetRefreshMode(RefreshMode.Paused);
            repo.WriteFile(path, "important work");

            driver.Press(PhysicalKey.Delete);
            var dialog = await driver.WaitForDialogAsync<ConfirmDialog>();

            Assert.Contains(
                dialog.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible),
                text => text.Text == $"{path} changed after you looked at it. The diff now shows the new content.");
            Assert.Equal("Cancel", (dialog.FocusManager!.GetFocusedElement() as Button)?.Content);
            await driver.WaitForAsync(() => Shows("important work"));
            WindowDriver.Press(dialog, PhysicalKey.Enter);
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);

            bool Shows(string text) => driver.Tab.ChangesDiffLines?.Any(line => line.Text == text) == true;
        });
    }

    [Fact]
    public async Task DiscardDialog_CountsOnlyTheNewFilesThatStillExist()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "first");
        repo.Commit("Add a file");
        repo.WriteFile("a.txt", "changed");
        repo.WriteFile("new1.txt", "new");
        repo.WriteFile("new2.txt", "new");
        await app.RunAsync(async driver =>
        {
            await OpenChangesAsync(driver, repo);
            var tab = driver.Tab;
            tab.SetRefreshMode(RefreshMode.Paused);
            WindowDriver.Click(UnstagedRow(driver, "a.txt"));
            driver.Press(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
            driver.Press(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
            await driver.WaitForAsync(() => tab.SelectedChanges.Count == 3);

            // The listing is older than the disk now: new2.txt is gone.
            await DeleteWhenReleasedAsync(driver, Path.Combine(repo.RepoPath, "new2.txt"));
            driver.Press(PhysicalKey.Delete);
            var dialog = await driver.WaitForDialogAsync<ConfirmDialog>();

            var texts = dialog.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text ?? string.Empty).ToList();
            Assert.Contains(texts, text => text.Contains($"1 untracked file is moved to the {PlatformShell.TrashName}.", StringComparison.Ordinal));
            Assert.DoesNotContain(texts, text => text.Contains("2 untracked files", StringComparison.Ordinal));
            WindowDriver.Press(dialog, PhysicalKey.Escape);
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
        });
    }

    [Fact]
    public async Task DiscardDialog_NamesTheSurvivingNewFile_WhenTheFirstOneIsGone()
    {
        using var repo = CreateRepoWithUntrackedFiles();
        await app.RunAsync(async driver =>
        {
            await OpenChangesAsync(driver, repo, files: 2);
            var tab = driver.Tab;
            tab.SetRefreshMode(RefreshMode.Paused);
            WindowDriver.Click(UnstagedRow(driver, "new1.txt"));
            driver.Press(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
            await driver.WaitForAsync(() => tab.SelectedChanges.Count == 2);

            // The listing is older than the disk now: the first selected file is gone.
            await DeleteWhenReleasedAsync(driver, Path.Combine(repo.RepoPath, "new1.txt"));
            driver.Press(PhysicalKey.Delete);
            var dialog = await driver.WaitForDialogAsync<ConfirmDialog>();

            var texts = dialog.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text ?? string.Empty).ToList();
            Assert.Contains(texts, text => text == "Delete 'new2.txt'?");
            Assert.DoesNotContain(texts, text => text == "Delete 'new1.txt'?");

            dialog.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Content is string text && text != "Cancel")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
            await driver.WaitForIdleAsync();

            Assert.Equal("new two", app.Bin.Files["new2.txt"]);
            Assert.False(app.Bin.Files.ContainsKey("new1.txt"));
        });
    }

    [Fact]
    public async Task DiscardDialog_ListsOnlyTheSurvivingNewFiles()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "first");
        repo.Commit("Add a file");
        repo.WriteFile("new1.txt", "new one");
        repo.WriteFile("new2.txt", "new two");
        repo.WriteFile("new3.txt", "new three");
        await app.RunAsync(async driver =>
        {
            await OpenChangesAsync(driver, repo, files: 3);
            var tab = driver.Tab;
            tab.SetRefreshMode(RefreshMode.Paused);
            WindowDriver.Click(UnstagedRow(driver, "new1.txt"));
            driver.Press(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
            driver.Press(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
            await driver.WaitForAsync(() => tab.SelectedChanges.Count == 3);

            // The listing is older than the disk now: the first selected file is gone.
            await DeleteWhenReleasedAsync(driver, Path.Combine(repo.RepoPath, "new1.txt"));
            driver.Press(PhysicalKey.Delete);
            var dialog = await driver.WaitForDialogAsync<ConfirmDialog>();

            var texts = dialog.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text ?? string.Empty).ToList();
            Assert.Contains(texts, text => text == "Delete 2 files?");
            Assert.Contains(texts, text => text == "new2.txt");
            Assert.Contains(texts, text => text == "new3.txt");
            Assert.DoesNotContain(texts, text => text == "new1.txt");

            dialog.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Content is string text && text != "Cancel")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
            await driver.WaitForIdleAsync();

            Assert.Equal("new two", app.Bin.Files["new2.txt"]);
            Assert.Equal("new three", app.Bin.Files["new3.txt"]);
            Assert.False(app.Bin.Files.ContainsKey("new1.txt"));
        });
    }

    [Fact]
    public async Task DiscardDialog_AllSelectedNewFilesGone_ShowsTheNeutralError()
    {
        using var repo = CreateRepoWithUntrackedFiles();
        await app.RunAsync(async driver =>
        {
            await OpenChangesAsync(driver, repo, files: 2);
            var tab = driver.Tab;
            tab.SetRefreshMode(RefreshMode.Paused);
            WindowDriver.Click(UnstagedRow(driver, "new1.txt"));
            driver.Press(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
            await driver.WaitForAsync(() => tab.SelectedChanges.Count == 2);

            await DeleteWhenReleasedAsync(driver, Path.Combine(repo.RepoPath, "new1.txt"));
            await DeleteWhenReleasedAsync(driver, Path.Combine(repo.RepoPath, "new2.txt"));
            driver.Press(PhysicalKey.Delete);
            var error = await driver.WaitForDialogAsync<ErrorDialog>();

            var texts = error.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text ?? string.Empty).ToList();
            Assert.Contains(texts, text => text == "Nothing to discard. The selected files are no longer on disk.");
            error.Close();
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
        });
    }

    // The diff loader can still hold the shown file open. On Windows that denies the delete until the stream closes.
    private static async Task DeleteWhenReleasedAsync(WindowDriver driver, string path)
    {
        await driver.WaitForAsync(() =>
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }

            return !File.Exists(path);
        });
    }

    private static TempRepo CreateRepoWithUntrackedFiles() =>
        RepoStart.Create("changes:untracked", repo =>
        {
            repo.WriteFile("a.txt", "first");
            repo.Commit("Add a file");
            repo.WriteFile("new1.txt", "new one");
            repo.WriteFile("new2.txt", "new two");
        });

    [Fact]
    public async Task EmptyState_OffersFourActions_AndAmendCanBeCancelled()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "first");
        repo.Commit("Add a file");
        var head = repo.Run("rev-parse", "HEAD").StandardOutput;
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            var actions = driver.Find<UniformGrid>("ChangesEmptyActions");
            await driver.WaitForAsync(() => tab.ShowChangesPlaceholder && actions.IsEffectivelyVisible && actions.Bounds.Width > 0);
            var buttons = actions.Children.Cast<Button>().ToList();
            Assert.Equal([driver.ViewModel.OpenInFolderLabel, "Terminal", "Show history", "Amend last commit…"], buttons.Select(button => button.Content));
            Assert.All(buttons, button => Assert.Contains("outline", button.Classes));

            buttons[3].Focus(NavigationMethod.Tab);
            driver.Press(PhysicalKey.Enter);
            await driver.WaitForAsync(() => tab.Amend && !tab.ShowChangesPlaceholder);
            var message = driver.Find<TextBox>("CommitMessageBox");
            await driver.WaitForAsync(() => message.IsFocused, () => $"the focus is on {FocusedElement(driver)}");

            var amend = driver.Window.GetVisualDescendants().OfType<CheckBox>().Single(box => box.Content is "Amend");
            await driver.WaitForAsync(() => amend.IsEffectivelyVisible && amend.Bounds.Width > 0);
            WindowDriver.Click(amend);

            await driver.WaitForAsync(() => !tab.Amend && tab.ShowChangesPlaceholder);
            await driver.WaitForIdleAsync();
            Assert.Equal(head, repo.Run("rev-parse", "HEAD").StandardOutput);
        });
    }

    [Fact]
    public async Task EmptyState_WithoutCommits_OffersNoAmend()
    {
        using var repo = new TempRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 0);
            driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            var amend = (Button)driver.Find<UniformGrid>("ChangesEmptyActions").Children[3];
            await driver.WaitForAsync(() => tab.HasNoCommits && amend.IsEffectivelyVisible);

            Assert.False(amend.IsEffectivelyEnabled);
            Assert.Equal("The repository has no commits yet.", ToolTip.GetTip(amend));
        });
    }

    private static TempRepo CreateRepoWithChanges() =>
        RepoStart.Create("changes:modified", repo =>
        {
            string[] files = ["a.txt", "b.txt", "c.txt"];
            foreach (var file in files)
            {
                repo.WriteFile(file, "first");
            }

            repo.Commit("Add files");
            foreach (var file in files)
            {
                repo.WriteFile(file, "changed");
            }
        });

    private static async Task OpenChangesAsync(WindowDriver driver, TempRepo repo, int files = 3)
    {
        var tab = await driver.OpenAsync(repo, commits: 1);
        driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
        await driver.WaitForAsync(
            () => tab.IsChangesView && UnstagedList(driver).GetRealizedContainers().Count() == files,
            () => $"{tab.UnstagedChanges.Count} unstaged files");
    }

    private static ListBox UnstagedList(WindowDriver driver) => driver.Find<ListBox>("UnstagedChangesList");

    private static Control UnstagedRow(WindowDriver driver, string path) =>
        UnstagedList(driver).GetRealizedContainers().Single(row => row.DataContext is ChangeFileRow { File.Path: var file } && file == path);

    private static object? FocusedElement(WindowDriver driver) => driver.Window.FocusManager!.GetFocusedElement();

    private static FileChangeItem? FocusedFile(WindowDriver driver) =>
        ((FocusedElement(driver) as Control)?.DataContext as ChangeFileRow)?.File;

    private static string StagedFiles(TempRepo repo) => repo.Run("diff", "--cached", "--name-only").StandardOutput.Trim();
}
