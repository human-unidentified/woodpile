using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Ops;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

// "Discard" of selected files or a folder has no progress sheet. Its error is a dialog, and a close must not lose it.
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CloseDuringQuietDiscardWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task SelectedDiscardThatFailsDuringTheClose_ShowsItsError(bool wholeWindow, bool withQuestion)
    {
        using var repo = HistoryRepo.Create(1);
        repo.WriteFile("file.txt", "edited");
        using var release = new ManualResetEventSlim();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var closed = false;
            driver.Window.Closed += (_, _) => closed = true;
            var operations = driver.ViewModel.Operations;
            if (!withQuestion)
            {
                // A slow machine needs more than the normal wait for the command, and then the close asks.
                tab.QuietCommandWait = TimeSpan.FromSeconds(30);
            }

            var restoring = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void FailTheRestore(string output)
            {
                if (output.StartsWith('$') && output.Contains(" restore ", StringComparison.Ordinal))
                {
                    restoring.SetResult();
                    release.Wait(TimeSpan.FromSeconds(20));
                    // Another git process takes the index.
                    repo.WriteFile(".git/index.lock", string.Empty);
                }
            }

            var run = operations.RunQuietAsync(tab, "Discard", token => tab.DiscardChangesAsync(
                new DiscardSelection(["file.txt"], [], [], [], [], false),
                new Dictionary<string, FileStamp?>(),
                FailTheRestore,
                token));
            await restoring.Task;
            try
            {
                if (wholeWindow)
                {
                    driver.Window.Close();
                }
                else
                {
                    driver.Press(PhysicalKey.W, WindowDriver.PlatformModifier);
                }

                if (withQuestion)
                {
                    var question = await driver.WaitForDialogAsync<ConfirmDialog>();
                    question.GetVisualDescendants().OfType<Button>()
                        .Single(button => button.Content is string text && text != "Cancel")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await driver.WaitForAsync(() => wholeWindow ? operations.CloseAfterOperations : tab.Progress.IsClosing);
                }
            }
            finally
            {
                release.Set();
            }

            await driver.WaitForAsync(() => closed || driver.Window.OwnedWindows.OfType<ErrorDialog>().Any());
            Assert.False(closed);
            await driver.WaitForAsync(() => wholeWindow ? !operations.CloseAfterOperations
                : withQuestion ? driver.ViewModel.Tabs.Count == 0 : driver.ViewModel.Tabs.Contains(tab));
            // The error can open before the first close ends, and a close that comes then is ignored.
            await driver.WaitForAsync(() => !driver.ViewModel.Closing.IsCloseRunning);
            var error = driver.Window.OwnedWindows.OfType<ErrorDialog>().Single();
            Assert.Contains(
                error.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text?.Contains("Git did not restore every file.", StringComparison.Ordinal) == true);
            Assert.False(closed);
            if (!withQuestion)
            {
                Assert.Empty(driver.Window.OwnedWindows.OfType<ConfirmDialog>());
            }

            error.Close();
            await run;
            if (!wholeWindow && !withQuestion)
            {
                driver.Press(PhysicalKey.W, WindowDriver.PlatformModifier);
                await driver.ConfirmCloseAsync(driver.Window);
                await driver.WaitForAsync(() => driver.ViewModel.Tabs.Count == 0);
            }
        });
    }
}
