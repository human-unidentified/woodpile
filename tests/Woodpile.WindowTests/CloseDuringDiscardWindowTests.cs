using System.Collections;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Ops;
using Woodpile.Platform.Storage;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

// A close asks first. Then the user reads each result once: in the question or in one error dialog.
// The window has the real shell, so no test here has a new file on disk.
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CloseDuringDiscardWindowTests(HeadlessApp app)
{
    private static readonly Dictionary<string, FileStamp?> NoStamps = [];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscardAllThatFailsDuringTheClose_ShowsItsErrorBeforeTheTabIsGone(bool wholeWindow)
    {
        using var repo = CreateRepo();
        using var hold = new Hold();
        await app.RunAsync(async driver =>
        {
            var tab = await OpenAsync(driver, repo);
            var closed = WatchClosed(driver);
            var run = DiscardAllAsync(driver, tab, NoStamps, output =>
            {
                if (IsCommand(output, "restore"))
                {
                    hold.Wait();
                    // Another git process takes the index.
                    repo.WriteFile(".git/index.lock", string.Empty);
                }
            });

            await CloseAsync(driver, tab, wholeWindow, hold);

            await ReadOnlyErrorAsync(driver, closed, "Git did not restore every file.");
            await driver.WaitForAsync(() => IsGone(driver, closed, wholeWindow));
            await run;
        });
    }

    [Fact]
    public async Task CloseThatTheUserCancelsNextToTheError_KeepsTheWindowOpen()
    {
        using var repo = CreateRepo();
        using var hold = new Hold();
        await app.RunAsync(async driver =>
        {
            var tab = await OpenAsync(driver, repo);
            var closed = WatchClosed(driver);
            var run = DiscardAllAsync(driver, tab, NoStamps, output =>
            {
                if (IsCommand(output, "restore"))
                {
                    hold.Wait();
                    // Another git process takes the index.
                    repo.WriteFile(".git/index.lock", string.Empty);
                }
            });
            ConfirmDialog dontClose;
            try
            {
                await hold.Reached;
                driver.Window.Close();
                Confirm(await driver.WaitForDialogAsync<ConfirmDialog>());
                await driver.WaitForAsync(() => tab.Progress.StopRequested && driver.Window.OwnedWindows.Count == 0);
                driver.Window.Close();
                dontClose = await driver.WaitForDialogAsync<ConfirmDialog>();
            }
            finally
            {
                hold.Release();
            }

            await driver.WaitForAsync(() => HasError(driver));
            Confirm(dontClose);
            await driver.WaitForAsync(() => !driver.ViewModel.Operations.CloseAfterOperations);
            await ReadOnlyErrorAsync(driver, closed, "Git did not restore every file.");
            await run;
            // The close goes on in the UI queue after the error dialog.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

            Assert.False(closed());
            Assert.Same(tab, Assert.Single(driver.ViewModel.Tabs));
        });
    }

    [Fact]
    public async Task DoubleCloseTab_ShowsTheDiscardErrorOnce()
    {
        using var repo = CreateRepo();
        using var hold = new Hold();
        await app.RunAsync(async driver =>
        {
            var tab = await OpenAsync(driver, repo);
            var closed = WatchClosed(driver);
            var run = DiscardAllAsync(driver, tab, NoStamps, output =>
            {
                if (IsCommand(output, "restore"))
                {
                    hold.Wait();
                    // Another git process takes the index.
                    repo.WriteFile(".git/index.lock", string.Empty);
                }
            });
            var confirms = 0;
            try
            {
                await hold.Reached;
                await driver.WaitForAsync(() => CloseButton(driver, tab) is { Bounds.Width: > 0 });
                WindowDriver.ClickAtOnce(CloseButton(driver, tab)!);
                WindowDriver.ClickAtOnce(CloseButton(driver, tab)!);
                while (true)
                {
                    await driver.WaitForAsync(() =>
                        driver.Window.OwnedWindows.OfType<ConfirmDialog>().Any() || tab.Progress.StopRequested);
                    var question = driver.Window.OwnedWindows.OfType<ConfirmDialog>().FirstOrDefault();
                    if (question is null)
                    {
                        break;
                    }

                    Confirm(question);
                    confirms++;
                }
            }
            finally
            {
                hold.Release();
            }

            await ReadOnlyErrorAsync(driver, closed, "Git did not restore every file.");
            await driver.WaitForAsync(() => IsGone(driver, closed, wholeWindow: false));
            await run;
            // The close goes on in the UI queue after the error dialog.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

            Assert.Equal(1, confirms);
            Assert.False(closed());
            Assert.Empty(driver.Window.OwnedWindows);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscardAllThatRunsButChangedNothingYet_StopsAndSaysThatNothingWasDiscarded(bool wholeWindow)
    {
        using var repo = CreateRepo();
        using var hold = new Hold();
        await app.RunAsync(async driver =>
        {
            var tab = await OpenAsync(driver, repo);
            var closed = WatchClosed(driver);
            var run = DiscardAllAsync(driver, tab, new HoldingStamps(hold), _ => { });

            await CloseAsync(driver, tab, wholeWindow, hold);

            await ReadOnlyErrorAsync(driver, closed, "Stopped. Nothing was discarded.");
            await driver.WaitForAsync(() => IsGone(driver, closed, wholeWindow));
            await run;
        });

        Assert.Equal("edited", ReadFile(repo));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscardAllThatChangedTheIndex_GoesOnToItsEnd(bool wholeWindow)
    {
        using var repo = CreateRepo();
        using var hold = new Hold();
        await app.RunAsync(async driver =>
        {
            var tab = await OpenAsync(driver, repo);
            var closed = WatchClosed(driver);
            var run = DiscardAllAsync(driver, tab, NoStamps, output =>
            {
                if (IsCommand(output, "update-index"))
                {
                    hold.Wait();
                }
            });

            await CloseAsync(driver, tab, wholeWindow, hold);

            await driver.WaitForAsync(() => IsGone(driver, closed, wholeWindow));
            Assert.Null(await run);
        });

        Assert.Equal(HistoryRepo.Subject(1), ReadFile(repo));
        Assert.Empty(repo.Run("status", "--porcelain").StandardOutput);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscardAllThatWaitsForAnotherCommand_OnlyTheQuestionSaysThatItDoesNotRun(bool wholeWindow)
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await OpenAsync(driver, repo);
            var closed = WatchClosed(driver);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            // As a command of another worktree tab: it holds the queue.
            var other = tab.Session.RunMutatingAsync(_ => gate.Task);
            var run = DiscardAllAsync(driver, tab, NoStamps, _ => { });
            try
            {
                PressClose(driver, wholeWindow);
                var question = await driver.WaitForDialogAsync<ConfirmDialog>();
                Assert.Contains(TextsOf(question), text => text.EndsWith("they do not run.", StringComparison.Ordinal));
                Confirm(question);

                await driver.WaitForAsync(() => IsGone(driver, closed, wholeWindow) || HasError(driver));
                Assert.False(HasError(driver));
            }
            finally
            {
                gate.SetResult();
                await Task.WhenAll(other, run);
            }
        });

        Assert.Equal("edited", ReadFile(repo));
    }

    // "new.txt" is only in the index, so the discard has a step before the restore and moves nothing to the bin.
    private static TempRepo CreateRepo() =>
        RepoStart.Create("close-discard", repo =>
        {
            HistoryRepo.Fill(repo, 1);
            repo.WriteFile("new.txt", "new");
            repo.Run("add", "new.txt");
            File.Delete(Path.Combine(repo.RepoPath, "new.txt"));
            repo.WriteFile("file.txt", "edited");
        });

    private static string ReadFile(TempRepo repo) => File.ReadAllText(Path.Combine(repo.RepoPath, "file.txt"));

    private static async Task<RepoTabViewModel> OpenAsync(WindowDriver driver, TempRepo repo)
    {
        var tab = await driver.OpenAsync(repo, commits: 1);
        tab.SetRefreshMode(RefreshMode.Paused);
        return tab;
    }

    private static Func<bool> WatchClosed(WindowDriver driver)
    {
        var closed = false;
        driver.Window.Closed += (_, _) => closed = true;
        return () => closed;
    }

    private static Task<string?> DiscardAllAsync(
        WindowDriver driver,
        RepoTabViewModel tab,
        IReadOnlyDictionary<string, FileStamp?> shown,
        Action<string> onOutput) =>
        driver.ViewModel.Operations.RunAsync(
            tab,
            ProgressTitle.For("Discard all"),
            (_, token) => tab.DiscardAllChangesAsync(["file.txt", "new.txt"], [], shown, onOutput, token));

    private static bool IsCommand(string output, string command) =>
        output.StartsWith('$') && output.Contains($" {command} ", StringComparison.Ordinal);

    private static async Task CloseAsync(WindowDriver driver, RepoTabViewModel tab, bool wholeWindow, Hold hold)
    {
        try
        {
            await hold.Reached;
            PressClose(driver, wholeWindow);
            Confirm(await driver.WaitForDialogAsync<ConfirmDialog>());
            await driver.WaitForAsync(() => tab.Progress.StopRequested);
        }
        finally
        {
            hold.Release();
        }
    }

    private static void PressClose(WindowDriver driver, bool wholeWindow)
    {
        if (wholeWindow)
        {
            driver.Window.Close();
        }
        else
        {
            driver.Press(PhysicalKey.W, WindowDriver.PlatformModifier);
        }
    }

    private static void Confirm(ConfirmDialog question) =>
        question.GetVisualDescendants().OfType<Button>()
            .Single(button => button.Content is string text && text != "Cancel")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task ReadOnlyErrorAsync(WindowDriver driver, Func<bool> closed, string expected)
    {
        var error = await driver.WaitForDialogAsync<ErrorDialog>();
        Assert.Contains(TextsOf(error), text => text.Contains(expected, StringComparison.Ordinal));
        Assert.False(closed());
        error.Close();
    }

    private static Button? CloseButton(WindowDriver driver, RepoTabViewModel tab) =>
        driver.Window.GetVisualDescendants().OfType<Button>()
            .SingleOrDefault(button =>
                AutomationProperties.GetName(button) == "Close tab" && ReferenceEquals(button.DataContext, tab));

    private static bool HasError(WindowDriver driver) => driver.Window.OwnedWindows.OfType<ErrorDialog>().Any();

    private static bool IsGone(WindowDriver driver, Func<bool> closed, bool wholeWindow) =>
        wholeWindow ? closed() : driver.ViewModel.Tabs.Count == 0;

    private static IEnumerable<string> TextsOf(Window dialog) =>
        dialog.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text ?? string.Empty);

    /// <summary>Stops the discard at one place until the test goes on.</summary>
    private sealed class Hold : IDisposable
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _release = new();

        public Task Reached => _reached.Task.WaitAsync(TimeSpan.FromSeconds(20));

        public void Wait()
        {
            _reached.TrySetResult();
            Assert.True(_release.Wait(TimeSpan.FromSeconds(60)));
        }

        public void Release() => _release.Set();

        public void Dispose() => _release.Dispose();
    }

    /// <summary>The discard reads the stamps right before its first change.</summary>
    private sealed class HoldingStamps(Hold hold) : Dictionary<string, FileStamp?>, IEnumerable<KeyValuePair<string, FileStamp?>>
    {
        IEnumerator<KeyValuePair<string, FileStamp?>> IEnumerable<KeyValuePair<string, FileStamp?>>.GetEnumerator()
        {
            hold.Wait();
            return GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
