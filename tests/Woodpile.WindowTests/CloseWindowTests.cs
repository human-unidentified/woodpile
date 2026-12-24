using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CloseWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task CloseWhileACommandRuns_WaitsForGit()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            var closed = false;
            driver.Window.Closed += (_, _) => closed = true;
            var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var operations = driver.ViewModel.Operations;
            var run = operations.RunAsync(driver.Tab, "Pulling", (_, _) => gate.Task);

            driver.Window.Close();
            Confirm(await driver.WaitForDialogAsync<ConfirmDialog>());
            await driver.WaitForAsync(() => operations.CloseAfterOperations);

            Assert.False(closed);
            Assert.True(driver.Tab.Progress.StopRequested);
            gate.SetResult(null);
            await run;
            await driver.WaitForAsync(() => closed);
        });
    }

    [Fact]
    public async Task QuietCommandThatFailsDuringTheClose_KeepsTheWindowOpen()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var closed = false;
            driver.Window.Closed += (_, _) => closed = true;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var operations = driver.ViewModel.Operations;
            var run = operations.RunQuietAsync(tab, "Stage all", _ => tab.RunMutatingAsync(async _ =>
            {
                await gate.Task;
                throw new InvalidOperationException("broken");
            }));
            await driver.WaitForAsync(() => tab.IsBusy);

            driver.Window.Close();
            Confirm(await driver.WaitForDialogAsync<ConfirmDialog>());
            await driver.WaitForAsync(() => operations.CloseAfterOperations);
            gate.SetResult();

            var error = await driver.WaitForDialogAsync<ErrorDialog>();
            await driver.WaitForAsync(() => !operations.CloseAfterOperations);
            Assert.False(closed);
            error.Close();
            await run;
        });
    }

    private static void Confirm(ConfirmDialog dialog) =>
        dialog.GetVisualDescendants().OfType<Button>()
            .Single(button => button.Content is string text && text != "Cancel")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
