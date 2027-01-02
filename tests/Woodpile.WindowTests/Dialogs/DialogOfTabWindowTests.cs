using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DialogOfTabWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task SlowReadInOneTab_LetsAnotherTabOpenADialog()
    {
        using var slowRepo = HistoryRepo.Create(1);
        using var otherRepo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var slow = await driver.OpenAsync(slowRepo, commits: 1);
            var read = new TaskCompletionSource();
            var command = slow.DialogCommands.RunAsync(() => read.Task);
            await driver.OpenAsync(otherRepo, commits: 1);

            await ClickAsync(driver, "Tag");

            (await driver.WaitForDialogAsync<NewTagDialog>()).Close();
            read.SetResult();
            await command;
        });
    }

    [Fact]
    public async Task ClickDuringASlowRead_TurnsTheSpinnerOfTheTabOn()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var spinner = driver.Window.GetVisualDescendants().OfType<Border>().Single(border => border.Classes.Contains("tabSpinner"));
            var read = new TaskCompletionSource();
            var command = tab.DialogCommands.RunAsync(() => read.Task);
            Assert.DoesNotContain("running", spinner.Classes);

            await ClickAsync(driver, "Tag");

            await driver.WaitForAsync(() => spinner.Classes.Contains("running"));
            Assert.Empty(driver.Window.OwnedWindows);
            read.SetResult();
            await command;
            await driver.WaitForAsync(() => !spinner.Classes.Contains("running"));
        });
    }

    [Theory]
    [InlineData("Push", false)]
    [InlineData("Pull", false)]
    [InlineData("Merge", false)]
    [InlineData("Branch", false)]
    [InlineData("Tag", false)]
    [InlineData("Worktree", false)]
    [InlineData("Discard", false)]
    [InlineData("Push", true)]
    [InlineData("Tag", true)]
    public async Task TabThatIsNotActiveAfterTheRead_OpensNoDialog(string label, bool closeTab)
    {
        using var repo = HistoryRepo.Create(1);
        using var otherRepo = HistoryRepo.Create(1);
        repo.WriteFile("new.txt", "new");
        await app.RunAsync(async driver =>
        {
            var other = await driver.OpenAsync(otherRepo, commits: 1);
            var tab = await driver.OpenAsync(repo, commits: 1);
            await driver.WaitForAsync(() => tab.ChangesCount == 1);
            var opened = 0;
            using var openings = Window.WindowOpenedEvent.AddClassHandler<DialogBase>((_, _) => opened++);
            var button = await WaitForButtonAsync(driver, label);
            // git can answer before the next line of the test, so the read waits until the tab changed.
            var read = new TaskCompletionSource();
            tab.Session.Runner.StartGate = read.Task;

            WindowDriver.ClickAtOnce(button);
            var command = tab.DialogCommands.LastCommand;
            if (closeTab)
            {
                driver.ViewModel.CloseTab(tab);
            }

            driver.ViewModel.ActiveTab = other;
            Assert.False(command.IsCompleted);
            read.SetResult();

            // A command with a dialog ends only when the dialog closes.
            await driver.WaitForAsync(() => command.IsCompleted || opened > 0);
            Assert.Equal(0, opened);
            if (!closeTab)
            {
                // The command ended, so the tab can start the next one.
                driver.ViewModel.ActiveTab = tab;
                await ClickAsync(driver, label);
                await driver.WaitForAsync(() => opened == 1);
                WindowDriver.Press(driver.Window.OwnedWindows.Single(), PhysicalKey.Escape);
            }
        });
    }

    private static async Task ClickAsync(WindowDriver driver, string label) =>
        WindowDriver.Click(await WaitForButtonAsync(driver, label));

    private static async Task<ToolbarButton> WaitForButtonAsync(WindowDriver driver, string label)
    {
        var button = driver.Window.GetVisualDescendants().OfType<ToolbarButton>().Single(candidate => candidate.Label == label);
        await driver.WaitForAsync(() => button.IsEffectivelyEnabled);
        return button;
    }
}
