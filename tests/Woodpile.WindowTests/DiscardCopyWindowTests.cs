using Avalonia.Controls;
using Avalonia.VisualTree;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DiscardCopyWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task LeftoverCopy_ShowsInTheStatusBar_AndTheListChangesNothingOnClose()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "work");
        repo.Commit("Add a file");
        repo.WriteFile("a.txt", "newer");
        var folder = Directory.CreateDirectory(Path.Combine(repo.RepoPath, ".git", "woodpile-discard-test")).FullName;
        File.WriteAllText(Path.Combine(folder, "a.txt"), "work");
        File.WriteAllText(folder + ".path", "file\na.txt");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            var button = driver.Find<Button>("DiscardCopiesButton");
            await driver.WaitForAsync(() => button.IsEffectivelyVisible && button.Bounds.Width > 0);

            WindowDriver.ClickAtOnce(button);

            await driver.WaitForAsync(() => driver.Window.OwnedWindows.OfType<DiscardCopiesDialog>().Any(dialog => dialog.IsVisible));
            var dialog = driver.Window.OwnedWindows.OfType<DiscardCopiesDialog>().Single();
            var buttons = dialog.GetVisualDescendants().OfType<Button>().ToList();
            var restore = buttons.Single(candidate => candidate.Content as string == "Restore");
            var delete = buttons.Single(candidate => candidate.Content as string == "Delete");
            var close = buttons.Single(candidate => candidate.Content as string == "Close");
            Assert.False(restore.IsEnabled);
            Assert.False(delete.IsEnabled);
            Assert.True(close.IsDefault);
            var list = dialog.GetVisualDescendants().OfType<ListBox>().Single();
            list.SelectedIndex = 0;
            Assert.True(restore.IsEnabled);
            Assert.True(delete.IsEnabled);

            WindowDriver.ClickAtOnce(close);
            await driver.WaitForAsync(() => !dialog.IsVisible);
            Assert.Equal("newer", File.ReadAllText(Path.Combine(repo.RepoPath, "a.txt")));
            Assert.True(File.Exists(Path.Combine(folder, "a.txt")));
        });
    }
}
