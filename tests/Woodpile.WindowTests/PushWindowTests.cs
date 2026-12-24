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
public sealed class PushWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task PushButton_OpensTheDialog_AndEscPushesNothing()
    {
        using var repo = HistoryRepo.Create(1);
        var remote = AddBareRemote(repo);

        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            var button = driver.Window.GetVisualDescendants().OfType<ToolbarButton>().Single(item => item.Label == "Push");
            await driver.WaitForAsync(() => button.IsEffectivelyEnabled);

            WindowDriver.Click(button);
            var dialog = await driver.WaitForDialogAsync<PushDialog>();
            WindowDriver.Press(dialog, PhysicalKey.Escape);

            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
            Assert.Equal(string.Empty, driver.Tab.Progress.Title);
        });

        Assert.Empty(repo.Run("-C", remote, "for-each-ref").StandardOutput.Trim());
    }

    [Theory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Escape)]
    public async Task ForcePushQuestion_HasCancelAsDefault_AndTheKeyPushesNothing(PhysicalKey key)
    {
        using var repo = HistoryRepo.Create(1);
        var remote = AddBareRemote(repo);

        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            var flow = driver.ViewModel.Push.RunForCurrentBranchAsync(driver.Tab);
            var push = await driver.WaitForDialogAsync<PushDialog>();
            // "Force push" is the last option of the dialog.
            push.GetVisualDescendants().OfType<CheckBox>().Last().IsChecked = true;
            push.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Force push"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            var confirm = await driver.WaitForDialogAsync<ConfirmDialog>();
            var cancel = confirm.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault);
            Assert.Equal("Cancel", cancel.Content);
            Assert.True(cancel.IsFocused);
            WindowDriver.Press(confirm, key);

            await flow.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal(string.Empty, driver.Tab.Progress.Title);
        });

        Assert.Empty(repo.Run("-C", remote, "for-each-ref").StandardOutput.Trim());
    }

    // Inside ".git", so the folder goes away with the repository.
    private static string AddBareRemote(TempRepo repo)
    {
        var remote = Path.Combine(repo.RepoPath, ".git", "remote.git");
        repo.Run("init", "--bare", "--quiet", remote);
        repo.Run("remote", "add", "origin", remote);
        return remote;
    }
}
