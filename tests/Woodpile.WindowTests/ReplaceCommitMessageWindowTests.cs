using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ReplaceCommitMessageWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Question_HasTheFocusOnCancel_AndEnterKeepsTheText()
    {
        using var repo = HistoryRepo.Create(1);
        repo.WriteFile("new.txt", "new");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            // The setting makes the entry of the repository.
            driver.ViewModel.SetRepositoryDisplayName(tab.RepoPath, "repo");
            driver.ViewModel.GetRepositorySettings(tab.RepoPath).RememberCommitMessage("Recent message");
            driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            await driver.WaitForAsync(() => tab.ChangesCount == 1);
            tab.CommitMessage = "Typed text";
            var options = driver.Window.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Flyout is MenuFlyout { Items: [MenuItem { Header: "Bypass commit hooks" }, ..] });
            var flyout = (MenuFlyout)options.Flyout!;
            flyout.ShowAt(options);
            var recent = ((MenuItem)flyout.Items[^1]!).ItemsSource!.Cast<MenuItem>().Single();
            recent.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            flyout.Hide();

            var dialog = await driver.WaitForDialogAsync<ConfirmDialog>();
            var focused = dialog.FocusManager!.GetFocusedElement() as Button;
            Assert.Equal("Cancel", focused?.Content);
            Assert.True(focused!.IsDefault);
            WindowDriver.Press(dialog, PhysicalKey.Enter);

            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
            Assert.Equal("Typed text", tab.CommitMessage);
        });
    }
}
