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

    [Fact]
    public async Task StageBetweenTwoClicks_OpensOneDialog()
    {
        using var repo = HistoryRepo.Create(1);
        AddBareRemote(repo);
        repo.WriteFile("new.txt", "new");

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var button = driver.Window.GetVisualDescendants().OfType<ToolbarButton>().Single(item => item.Label == "Push");
            await driver.WaitForAsync(() => button.IsEffectivelyEnabled);
            var opened = 0;
            using var openings = Window.WindowOpenedEvent.AddClassHandler<DialogBase>((_, _) => opened++);

            WindowDriver.ClickAtOnce(button);
            var stage = driver.ViewModel.Operations.RunQuietAsync(tab, "Stage all", token => tab.StageAllAsync(cancellationToken: token));
            WindowDriver.ClickAtOnce(button);

            await stage;
            await driver.WaitForAsync(() => opened > 0);
            // The second click would read the same data as the first one. These reads start later, so they end later.
            for (var read = 0; read < 3; read++)
            {
                await tab.ShowCurrentStatusAsync();
                await tab.GetRemotesAsync();
                await tab.ResolveRemoteAsync();
            }

            Assert.Equal(1, opened);
            WindowDriver.Press(await driver.WaitForDialogAsync<DialogBase>(), PhysicalKey.Escape);
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
        });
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
