using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class UpdateSubmodulesWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateThatLeavesACommit_AsksAndEnterCancels(bool fromASubmoduleThatIsNotInitialized)
    {
        using var child = HistoryRepo.Create(1);
        using var repo = HistoryRepo.Create(1);
        repo.Run("submodule", "--quiet", "add", child.RepoPath, "libs/child");
        repo.Run("submodule", "--quiet", "add", child.RepoPath, "libs/other");
        repo.Commit("Add the submodules");
        repo.Run("submodule", "--quiet", "deinit", "libs/other");
        repo.Run("-C", "libs/child", "switch", "--quiet", "--detach");
        repo.Run(
            "-C", "libs/child", "-c", "user.name=Test", "-c", "user.email=test@example.com",
            "commit", "--quiet", "--allow-empty", "-m", "Only here");
        var head = Head();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            await driver.WaitForAsync(() => tab.WorktreeList.HasSubmoduleChanges && tab.WorktreeList.Submodules.Count == 2);
            if (fromASubmoduleThatIsNotInitialized)
            {
                driver.ViewModel.SidebarSubmodulesExpanded = true;
                var other = tab.WorktreeList.Submodules.Single(item => item.IsUninitialized);
                Button? Row() => driver.Window.GetVisualDescendants().OfType<Button>()
                    .SingleOrDefault(button => ReferenceEquals(button.DataContext, other) && button.Bounds.Width > 0);
                await driver.WaitForAsync(() => Row() is not null);
                Row()!.RaiseEvent(new ContextRequestedEventArgs());
                MenuItem? Open() => driver.Window.GetVisualDescendants().OfType<MenuItem>().SingleOrDefault(item => Equals(item.Header, "Open"));
                await driver.WaitForAsync(() => Open() is not null);
                Open()!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var question = await driver.WaitForDialogAsync<ConfirmDialog>();
                WindowDriver.ClickAtOnce(question.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Update submodules")));
                await driver.WaitForAsync(() => !driver.Window.OwnedWindows.Contains(question));
            }
            else
            {
                WindowDriver.ClickAtOnce(driver.Find<Button>("ChangesSubmodulesButton"));
            }

            var dialog = await driver.WaitForDialogAsync<ConfirmDialog>();
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == $"libs/child ({head[..7]})");

            WindowDriver.Press(dialog, PhysicalKey.Enter);

            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
            await driver.WaitForIdleAsync();
            Assert.Equal(head, Head());
        });

        string Head() => repo.Run("-C", "libs/child", "rev-parse", "HEAD").StandardOutput.Trim();
    }
}
