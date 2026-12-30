using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Woodpile.App;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Platform.Shell;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CloseConfirmationWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CrashDialog_CloseOrRestart_DoesNotAskAgain(bool restart)
    {
        await app.RunAsync(async driver =>
        {
            var dialog = new CrashDialog(CrashDialogKind.RestartOrClose, "An error occurred.", string.Empty, new PlatformShell());
            var answer = dialog.ShowDialog<bool>(driver.Window);
            var button = dialog.GetVisualDescendants().OfType<Button>()
                .Single(item => Equals(item.Content, restart ? "Restart Woodpile" : "Close Woodpile"));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(restart, await answer);
            driver.Window.CloseAfterError(restart ? StartMode.Restarted : null);
            await driver.WaitForAsync(() => !driver.Window.IsVisible
                || driver.Window.OwnedWindows.OfType<ConfirmDialog>().Any());
            Assert.Empty(driver.Window.OwnedWindows.OfType<ConfirmDialog>());
            Assert.False(driver.Window.IsVisible);
            Assert.Equal(restart ? StartMode.Restarted : null, driver.Window.RestartMode);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmergencyClose_WithRunningOperation_AsksOnlyToStopTheOperation(bool restart)
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var run = driver.ViewModel.Operations.RunAsync(tab, ProgressTitle.Pull, (_, _) => gate.Task);
            try
            {
                driver.Window.CloseAfterError(restart ? StartMode.Restarted : null);
                var dialog = await WaitForConfirmationAsync(driver, driver.Window);
                Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text?.Contains("running", StringComparison.OrdinalIgnoreCase) == true
                        || text.Text?.Contains("changing files", StringComparison.OrdinalIgnoreCase) == true);
                await driver.ConfirmCloseAsync(driver.Window);
                await driver.WaitForAsync(() => tab.Progress.StopRequested);
                gate.TrySetResult(null);
                await run;
                await driver.WaitForAsync(() => !driver.Window.IsVisible
                    || driver.Window.OwnedWindows.OfType<ConfirmDialog>().Any());
                Assert.Empty(driver.Window.OwnedWindows.OfType<ConfirmDialog>());
                Assert.False(driver.Window.IsVisible);
                Assert.Equal(restart ? StartMode.Restarted : null, driver.Window.RestartMode);
            }
            finally
            {
                gate.TrySetResult(null);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelEmergencyClose_LeavesTheOperationRunning(bool restart)
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var run = driver.ViewModel.Operations.RunAsync(tab, ProgressTitle.Pull, (_, _) => gate.Task);
            try
            {
                driver.Window.CloseAfterError(restart ? StartMode.Restarted : null);
                await CancelWithEscapeAsync(driver, driver.Window);
                await driver.WaitForAsync(() => driver.Window.RestartMode is null);
                Assert.True(driver.Window.IsVisible);
                Assert.True(tab.Progress.IsRunning);
                Assert.False(tab.Progress.StopRequested);
                Assert.Same(tab, Assert.Single(driver.ViewModel.Tabs));
            }
            finally
            {
                gate.TrySetResult(null);
                await run;
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClosingTab_AsksAndKeepsTheLastWindowOpen(bool keyboard)
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            async Task RequestAsync()
            {
                if (keyboard)
                {
                    driver.Press(PhysicalKey.W, WindowDriver.PlatformModifier);
                }
                else
                {
                    Button? close = null;
                    await driver.WaitForAsync(() => (close = CloseButton(driver, tab)) is { Bounds.Width: > 0 });
                    WindowDriver.Click(close!);
                }
            }

            await RequestAsync();
            await CancelWithEnterAsync(driver, driver.Window);
            Assert.Same(tab, Assert.Single(driver.ViewModel.Tabs));
            await RequestAsync();
            await CancelWithEscapeAsync(driver, driver.Window);
            Assert.Same(tab, Assert.Single(driver.ViewModel.Tabs));
            await RequestAsync();
            await driver.ConfirmCloseAsync(driver.Window);
            await driver.WaitForAsync(() => driver.ViewModel.Tabs.Count == 0);
            Assert.True(driver.Window.IsVisible);
        });
    }

    [Fact]
    public async Task ClosingMainWindow_CancelKeepsItOpenAndConfirmClosesIt()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.Window.Close();
            driver.Window.Close();
            await CancelWithEnterAsync(driver, driver.Window);
            Assert.True(driver.Window.IsVisible);
            Assert.Same(tab, Assert.Single(driver.ViewModel.Tabs));
            driver.Window.Close();
            await CancelWithEscapeAsync(driver, driver.Window);
            Assert.True(driver.Window.IsVisible);
            driver.Window.Close();
            await driver.ConfirmCloseAsync(driver.Window);
            await driver.WaitForAsync(() => !driver.Window.IsVisible);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClosingBrowseWindow_AsksAndLeavesTheRepositoryOpen(bool keyboard)
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.Press(PhysicalKey.E, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            var desktop = Assert.IsAssignableFrom<IClassicDesktopStyleApplicationLifetime>(Application.Current!.ApplicationLifetime);
            RepoBrowserWindow? browser = null;
            await driver.WaitForAsync(() => (browser = desktop.Windows.OfType<RepoBrowserWindow>().SingleOrDefault()) is { IsActive: true });

            void Request()
            {
                if (keyboard)
                {
                    WindowDriver.Press(browser!, PhysicalKey.W, WindowDriver.PlatformModifier);
                }
                else
                {
                    browser!.Close();
                }
            }

            Request();
            await CancelWithEnterAsync(driver, browser!);
            Assert.True(browser!.IsVisible);
            Request();
            await CancelWithEscapeAsync(driver, browser);
            Assert.True(browser.IsVisible);
            Request();
            await driver.ConfirmCloseAsync(browser);
            await driver.WaitForAsync(() => !browser.IsVisible);
            Assert.True(driver.Window.IsVisible);
            Assert.Same(tab, Assert.Single(driver.ViewModel.Tabs));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelCloseDuringOperation_LeavesTheOperationRunning(bool wholeWindow)
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var run = driver.ViewModel.Operations.RunAsync(tab, ProgressTitle.Pull, (_, _) => gate.Task);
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

                await CancelWithEscapeAsync(driver, driver.Window);
                Assert.False(tab.Progress.StopRequested);
                Assert.True(tab.Progress.IsRunning);
                Assert.True(driver.Window.IsVisible);
                Assert.Same(tab, Assert.Single(driver.ViewModel.Tabs));
            }
            finally
            {
                gate.TrySetResult(null);
                await run;
            }
        });
    }

    [Fact]
    public async Task ClosingTheHostWhileBrowseCloseIsPending_DoesNotOpenAnotherPrompt()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.Press(PhysicalKey.E, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            var desktop = Assert.IsAssignableFrom<IClassicDesktopStyleApplicationLifetime>(Application.Current!.ApplicationLifetime);
            RepoBrowserWindow? browser = null;
            await driver.WaitForAsync(() => (browser = desktop.Windows.OfType<RepoBrowserWindow>().SingleOrDefault()) is { IsActive: true });

            browser!.Close();
            driver.ViewModel.CloseTab(tab);
            await driver.WaitForAsync(() => !browser.IsVisible);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.Empty(browser.OwnedWindows.OfType<ConfirmDialog>());
        });
    }

    private static async Task CancelWithEnterAsync(WindowDriver driver, Window owner)
    {
        var dialog = await WaitForConfirmationAsync(driver, owner);
        var cancel = dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Cancel"));
        await driver.WaitForAsync(() => cancel.IsFocused);
        Assert.True(cancel.IsDefault);
        Assert.Single(owner.OwnedWindows.OfType<ConfirmDialog>());
        var confirm = dialog.GetVisualDescendants().OfType<Button>().Single(button => button != cancel);
        confirm.Focus();
        await driver.WaitForAsync(() => confirm.IsFocused);
        WindowDriver.Press(dialog, PhysicalKey.Enter);
        Assert.True(dialog.IsVisible);
        cancel.Focus();
        await driver.WaitForAsync(() => cancel.IsFocused);
        WindowDriver.Press(dialog, PhysicalKey.Enter);
        await driver.WaitForAsync(() => !dialog.IsVisible);
    }

    private static async Task CancelWithEscapeAsync(WindowDriver driver, Window owner)
    {
        var dialog = await WaitForConfirmationAsync(driver, owner);
        WindowDriver.Press(dialog, PhysicalKey.Escape);
        await driver.WaitForAsync(() => !dialog.IsVisible);
    }

    private static async Task<ConfirmDialog> WaitForConfirmationAsync(WindowDriver driver, Window owner)
    {
        ConfirmDialog? dialog = null;
        await driver.WaitForAsync(() => (dialog = owner.OwnedWindows.OfType<ConfirmDialog>().SingleOrDefault()) is not null);
        return dialog!;
    }

    private static Button? CloseButton(WindowDriver driver, RepoTabViewModel tab) =>
        driver.Window.GetVisualDescendants().OfType<Button>().SingleOrDefault(button =>
            AutomationProperties.GetName(button) == "Close tab" && ReferenceEquals(button.DataContext, tab));
}
