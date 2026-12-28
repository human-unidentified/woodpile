using Avalonia.Controls;
using Avalonia.Input;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ShortcutFocusWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task EscapeDuringFetch_IsKeptByTheMessageBox_AndStopsFromOutside()
    {
        using var remote = HistoryRepo.Create(1);
        using var repo = HistoryRepo.Create(1);
        repo.Run("remote", "add", "origin", remote.RepoPath);
        repo.WriteFile("file.txt", "changed");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            var message = driver.Find<TextBox>("CommitMessageBox");
            await driver.WaitForAsync(() => message.IsEffectivelyVisible && message.Bounds.Width > 0);
            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            var fetchDialog = await driver.WaitForDialogAsync<FetchDialog>();
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tab.Session.Runner.StartGate = gate.Task;
            try
            {
                WindowDriver.Press(fetchDialog, PhysicalKey.Enter);
                await driver.WaitForAsync(() => tab.Progress.IsRunning && tab.Progress.IsVisible, () => tab.Progress.Title);
                var cancelButton = driver.Find<Button>("ProgressCancelButton");
                await driver.WaitForAsync(() => cancelButton.IsFocused, () => $"the focus is on {driver.Window.FocusManager?.GetFocusedElement()}");
                message.Text = "draft";
                message.Focus(NavigationMethod.Tab);
                await driver.WaitForAsync(() => message.IsFocused);
                message.SelectAll();
                Assert.True(message.SelectionStart < message.SelectionEnd);

                driver.Press(PhysicalKey.Escape);

                await driver.WaitForAsync(
                    () => message.SelectionStart == message.SelectionEnd,
                    () => $"selection {message.SelectionStart}..{message.SelectionEnd}");
                Assert.Empty(driver.Window.OwnedWindows.OfType<ConfirmDialog>());
                Assert.False(tab.Progress.StopRequested);
                Assert.True(tab.Progress.IsRunning);
                Assert.True(message.IsFocused);

                cancelButton.Focus();
                await driver.WaitForAsync(() => cancelButton.IsFocused);
                driver.Press(PhysicalKey.Escape);

                var dialog = await driver.WaitForDialogAsync<ConfirmDialog>();
                Assert.Equal("Stop operation", dialog.Title);
                WindowDriver.Press(dialog, PhysicalKey.Escape);
                await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
                Assert.False(tab.Progress.StopRequested);
            }
            finally
            {
                tab.Session.Runner.StartGate = Task.CompletedTask;
                gate.TrySetResult();
            }

            await driver.WaitForIdleAsync();
        });
    }
}
