using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class WorktreeLabelsWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedSave_ShowsItsError(bool leaveTheTab)
    {
        using var repo = HistoryRepo.Create(1);
        using var otherRepo = HistoryRepo.Create(1);
        // Inside ".git", so the folder goes away with the repository.
        repo.Run("worktree", "add", "--quiet", "-b", "linked", Path.Combine(repo.RepoPath, ".git", "linked"));
        await app.RunAsync(async driver =>
        {
            var other = await driver.OpenAsync(otherRepo, commits: 1);
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.ViewModel.SidebarWorktreesExpanded = true;
            // Another message can replace the error at once.
            var messages = new List<string>();
            driver.ViewModel.PropertyChanged += (_, _) => messages.Add(driver.ViewModel.StatusMessage);
            await driver.WaitForAsync(() => WorktreeButton(driver, tab) is { Bounds.Width: > 0 });
            var button = WorktreeButton(driver, tab)!;
            button.BringIntoView();
            await driver.WaitForAsync(() => button.IsEffectivelyVisible);
            button.RaiseEvent(new ContextRequestedEventArgs());
            await driver.WaitForAsync(() => FindEditItem(driver) is not null);
            FindEditItem(driver)!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var dialog = await driver.WaitForDialogAsync<WorktreeMetadataDialog>();
            // A folder in the place of the file: the save cannot read or replace it.
            Directory.CreateDirectory(Path.Combine(repo.RepoPath, ".git", "worktrees", "linked", "woodpile.json"));
            dialog.GetVisualDescendants().OfType<TextBox>().First().Text = "Changed";
            var queue = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var before = tab.Session.RunMutatingAsync(_ => queue.Task);

            dialog.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Content, "Save"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await driver.WaitForAsync(() => tab.IsBusy);
            if (leaveTheTab)
            {
                driver.ViewModel.ActiveTab = other;
            }

            queue.SetResult();
            await before;

            if (leaveTheTab)
            {
                await driver.WaitForAsync(() => messages.Any(text => text.StartsWith("Could not save the labels of linked. ", StringComparison.Ordinal)));
                Assert.Empty(driver.Window.OwnedWindows);
            }
            else
            {
                (await driver.WaitForDialogAsync<ErrorDialog>()).Close();
            }
        });
    }

    private static Button? WorktreeButton(WindowDriver driver, RepoTabViewModel tab) =>
        tab.Worktrees.Count == 1
            ? driver.Window.GetVisualDescendants().OfType<Button>().SingleOrDefault(button => ReferenceEquals(button.DataContext, tab.Worktrees[0]) && button.Classes.Contains("it"))
            : null;

    private static MenuItem? FindEditItem(WindowDriver driver) =>
        driver.Window.GetVisualDescendants().OfType<MenuItem>().SingleOrDefault(item => Equals(item.Header, "Edit labels..."));
}
