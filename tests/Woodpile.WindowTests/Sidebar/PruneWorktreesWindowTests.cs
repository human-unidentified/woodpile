using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PruneWorktreesWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PruneThatLosesCommits_AsksAndEnterCancels(bool fromTheMenu)
    {
        using var repo = HistoryRepo.Create(1);
        // Inside ".git", so the folder goes away with the repository.
        var path = Path.Combine(repo.RepoPath, ".git", "linked");
        repo.Run("worktree", "add", "--quiet", "--detach", path);
        repo.Run("-C", path, "commit", "--quiet", "--allow-empty", "-m", "Only here");
        var head = repo.Run("-C", path, "rev-parse", "HEAD").StandardOutput.Trim();
        TestDirectory.Delete(path);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.ViewModel.SidebarWorktreesExpanded = true;
            await driver.WaitForAsync(() => tab.WorktreeList.HasPrunableWorktrees);
            if (fromTheMenu)
            {
                await driver.WaitForAsync(() => WorktreeButton() is { Bounds.Width: > 0 });
                WorktreeButton()!.RaiseEvent(new ContextRequestedEventArgs());
                await driver.WaitForAsync(() => MenuItemOf() is not null);
                MenuItemOf()!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
            else
            {
                await driver.WaitForAsync(() => PruneButton() is { IsEffectivelyVisible: true });
                WindowDriver.ClickAtOnce(PruneButton()!);
            }

            var dialog = await driver.WaitForDialogAsync<ConfirmDialog>();
            Assert.Contains(
                dialog.GetVisualDescendants().OfType<TextBlock>(),
                block => block.Text?.EndsWith($"({head[..7]})", StringComparison.Ordinal) == true);

            WindowDriver.Press(dialog, PhysicalKey.Enter);

            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
            await driver.WaitForIdleAsync();
            Assert.Contains("linked", repo.Run("worktree", "list").StandardOutput);

            Button? WorktreeButton() => tab.WorktreeList.Worktrees.Count == 1
                ? driver.Window.GetVisualDescendants().OfType<Button>()
                    .SingleOrDefault(button => ReferenceEquals(button.DataContext, tab.WorktreeList.Worktrees[0]) && button.Classes.Contains("it"))
                : null;
            MenuItem? MenuItemOf() => driver.Window.GetVisualDescendants().OfType<MenuItem>()
                .SingleOrDefault(item => Equals(item.Header, "Prune missing worktrees…"));
            Button? PruneButton() => driver.Window.GetVisualDescendants().OfType<Button>()
                .SingleOrDefault(button => Equals(button.Content, "Prune missing"));
        });
    }
}
