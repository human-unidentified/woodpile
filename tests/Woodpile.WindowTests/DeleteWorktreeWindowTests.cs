using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DeleteWorktreeWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DetachedHeadWithOwnCommits_SaysWhereTheCommitsAre(bool confirm)
    {
        using var repo = HistoryRepo.Create(1);
        var path = AddWorktree(repo, "--detach");
        repo.Run("-C", path, "commit", "--quiet", "--allow-empty", "-m", "Only here");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var messages = new List<string>();
            driver.ViewModel.PropertyChanged += (_, _) => messages.Add(driver.ViewModel.StatusMessage);
            var dialog = await OpenDialogAsync(driver, tab);
            Assert.Contains(
                "This worktree is on a detached HEAD, and no branch or tag has its last commits. Woodpile keeps them in Actions > Backups as detached-linked.",
                VisibleTextsOf(dialog));

            await AnswerAsync(driver, dialog, confirm);

            var backups = repo.Run("for-each-ref", "--format=%(subject)", "refs/woodpile/backup/branch/").StandardOutput.Trim();
            Assert.Equal(confirm ? "Only here" : string.Empty, backups);
            Assert.Equal(!confirm, Directory.Exists(path));
            Assert.Equal(confirm, messages.Contains("Worktree linked deleted. Its commits are in Actions > Backups as detached-linked."));
        });
    }

    [Fact]
    public async Task FolderThatIsAlreadyGone_DeletesTheEntryAndKeepsTheCommits()
    {
        using var repo = HistoryRepo.Create(1);
        var path = AddWorktree(repo, "--detach");
        repo.Run("-C", path, "commit", "--quiet", "--allow-empty", "-m", "Only here");
        File.WriteAllText(Path.Combine(path, "new.txt"), "new");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var dialog = await OpenDialogAsync(driver, tab, () => TestDirectory.Delete(path));
            Assert.Contains("The folder of this worktree is already gone. Only its entry in git is deleted.", VisibleTextsOf(dialog));

            await AnswerAsync(driver, dialog, confirm: true);

            Assert.DoesNotContain("linked", repo.Run("worktree", "list").StandardOutput);
            Assert.Equal("Only here", repo.Run("for-each-ref", "--format=%(subject)", "refs/woodpile/backup/branch/").StandardOutput.Trim());
        });
    }

    // Inside ".git", so the folder goes away with the repository.
    private static string AddWorktree(TempRepo repo, params string[] options)
    {
        var path = Path.Combine(repo.RepoPath, ".git", "linked");
        repo.Run(["worktree", "add", "--quiet", .. options, path]);
        return path;
    }

    private static async Task<DeleteWorktreeDialog> OpenDialogAsync(WindowDriver driver, RepoTabViewModel tab, Action? beforeClick = null)
    {
        driver.ViewModel.SidebarWorktreesExpanded = true;
        await driver.WaitForAsync(() => WorktreeButton(driver, tab) is { Bounds.Width: > 0 });
        var button = WorktreeButton(driver, tab)!;
        button.BringIntoView();
        await driver.WaitForAsync(() => button.IsEffectivelyVisible);
        button.RaiseEvent(new ContextRequestedEventArgs());
        await driver.WaitForAsync(() => FindDeleteItem(driver) is not null);
        var delete = FindDeleteItem(driver)!;
        beforeClick?.Invoke();
        delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        return await driver.WaitForDialogAsync<DeleteWorktreeDialog>();
    }

    /// <summary>Enter is the answer of a user who does not read: it must cancel.</summary>
    private static async Task AnswerAsync(WindowDriver driver, DeleteWorktreeDialog dialog, bool confirm)
    {
        if (confirm)
        {
            WindowDriver.ClickAtOnce(ButtonOf(dialog, "Delete"));
            await driver.WaitForAsync(() => driver.Tab.Progress.Title == "Remove worktree" && !driver.Tab.Progress.IsRunning);
        }
        else
        {
            WindowDriver.Press(dialog, PhysicalKey.Enter);
        }

        await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
        await driver.WaitForIdleAsync();
    }

    private static Button? WorktreeButton(WindowDriver driver, RepoTabViewModel tab) =>
        tab.Worktrees.Count == 1
            ? driver.Window.GetVisualDescendants().OfType<Button>().SingleOrDefault(button => ReferenceEquals(button.DataContext, tab.Worktrees[0]) && button.Classes.Contains("it"))
            : null;

    private static MenuItem? FindDeleteItem(WindowDriver driver) =>
        driver.Window.GetVisualDescendants().OfType<MenuItem>().SingleOrDefault(item => Equals(item.Header, "Delete worktree..."));

    private static Button ButtonOf(Window dialog, string text) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, text));

    private static IReadOnlyList<string> VisibleTextsOf(Window dialog) =>
        dialog.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? string.Empty).ToList();
}
