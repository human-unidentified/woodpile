using Avalonia.Controls;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class StashDiffWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task ShowChanges_AfterAnotherStashWasAdded_ShowsTheClickedStash()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base");
        repo.Commit("Base");
        repo.WriteFile("file.txt", "old stash content");
        repo.WriteFile("old-new.txt", "old new file");
        repo.Run("stash", "push", "--include-untracked", "-m", "Old stash");

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            await driver.WaitForAsync(() => tab.Stashes.Count == 1, () => $"{tab.Stashes.Count} stashes");
            var oldStash = tab.Stashes[0];
            Assert.Equal("stash@{0}", oldStash.RefName);

            driver.ViewModel.SidebarStashExpanded = true;
            await driver.WaitForAsync(
                () => StashButton(driver, oldStash) is { IsEffectivelyVisible: true, Bounds.Width: > 0 });
            var button = StashButton(driver, oldStash)!;

            // No await between the external stash and the click: the sidebar still holds the old row,
            // as it does for a user who clicks before the refresh runs.
            repo.WriteFile("file.txt", "new stash content");
            repo.WriteFile("new-new.txt", "new new file");
            repo.Run("stash", "push", "--include-untracked", "-m", "New stash");
            WindowDriver.ClickAtOnce(button);

            var dialog = await driver.WaitForDialogAsync<DiffPreviewDialog>();
            var view = dialog.GetVisualDescendants().OfType<DiffViewControl>().Single();
            await driver.WaitForAsync(() => view.Lines is { Count: > 0 });
            var lines = view.Lines!;
            Assert.Contains(lines, line => line.Text == "old stash content");
            Assert.Contains(lines, line => line.Text == "old-new.txt");
            Assert.DoesNotContain(lines, line => line.Text == "new stash content");
            Assert.DoesNotContain(lines, line => line.Text == "new-new.txt");

            dialog.Close();
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
        });
    }

    private static Button? StashButton(WindowDriver driver, StashItem entry) =>
        driver.Window.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => ReferenceEquals(button.DataContext, entry));
}
