using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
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
            var run = operations.RunAsync(driver.Tab, ProgressTitle.Pull, (_, _) => gate.Task);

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
            var run = operations.RunQuietAsync(tab, "Stage all", token => tab.RunMutatingAsync(async _ =>
            {
                await gate.Task;
                throw new InvalidOperationException("broken");
            }, token));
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CloseWhileStageWaitsInTheQueue_ClosesAtOnceAndStagesNothing(bool wholeWindow)
    {
        using var repo = HistoryRepo.Create(1);
        repo.WriteFile("new.txt", "new");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var closed = false;
            driver.Window.Closed += (_, _) => closed = true;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            // As a command of another worktree tab: it holds the queue, but this tab is not busy with it.
            var other = tab.Session.RunMutatingAsync(_ => gate.Task);
            var stage = StageAllAsync(driver, tab);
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

                var dialog = await driver.WaitForDialogAsync<ConfirmDialog>();
                Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), text => text.Text?.EndsWith("they do not run.", StringComparison.Ordinal) == true);
                Confirm(dialog);

                await driver.WaitForAsync(() => wholeWindow ? closed : driver.ViewModel.Tabs.Count == 0);
            }
            finally
            {
                gate.SetResult();
                await Task.WhenAll(other, stage);
            }
        });

        Assert.Empty(StagedFiles(repo));
    }

    [Fact]
    public async Task CancelledClose_DropsTheWaitingStageAndRunsTheNextOne()
    {
        using var repo = HistoryRepo.Create(1);
        repo.WriteFile("new.txt", "new");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var operations = driver.ViewModel.Operations;
            var run = operations.RunQuietAsync(tab, "Stage", token => tab.RunMutatingAsync(_ => gate.Task, token));
            var waiting = StageAllAsync(driver, tab);
            try
            {
                driver.Window.Close();
                Confirm(await driver.WaitForDialogAsync<ConfirmDialog>());
                await driver.WaitForAsync(() => operations.CloseAfterOperations && driver.Window.OwnedWindows.Count == 0);
                await driver.WaitForAsync(() => waiting.IsCompleted);
                driver.Window.Close();
                Confirm(await driver.WaitForDialogAsync<ConfirmDialog>());
                await driver.WaitForAsync(() => !operations.CloseAfterOperations);
            }
            finally
            {
                gate.SetResult();
                await Task.WhenAll(run, waiting);
            }

            Assert.Empty(StagedFiles(repo));

            await StageAllAsync(driver, tab);
        });

        Assert.Equal("new.txt", StagedFiles(repo));
    }

    private static Task StageAllAsync(WindowDriver driver, RepoTabViewModel tab) =>
        driver.ViewModel.Operations.RunQuietAsync(tab, "Stage all", token => tab.StageAllAsync(cancellationToken: token));

    private static string StagedFiles(TempRepo repo) => repo.Run("diff", "--cached", "--name-only").StandardOutput.Trim();

    private static void Confirm(ConfirmDialog dialog) =>
        dialog.GetVisualDescendants().OfType<Button>()
            .Single(button => button.Content is string text && text != "Cancel")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
