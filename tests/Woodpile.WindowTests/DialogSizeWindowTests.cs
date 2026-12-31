using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DialogSizeWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task ResizedDialog_OpensAgainWithThatSize_WithinItsMinimumAndTheScreen()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "a\n");
        repo.Commit("First");
        repo.Branch("feature");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);

            async Task OpenAsync(Func<BranchCompareDialog, Task> use)
            {
                var flow = driver.ViewModel.BranchCompare.CompareLocalBranchAsync(tab, "feature");
                var dialog = await driver.WaitForDialogAsync<BranchCompareDialog>();
                await use(dialog);
                Dispatcher.UIThread.RunJobs();
                Dispatcher.UIThread.RunJobs();
                dialog.Close();
                await flow;
            }

            async Task ResizeAsync(BranchCompareDialog dialog, double width, double height)
            {
                dialog.Width = width;
                dialog.Height = height;
                await driver.WaitForAsync(() => dialog.ClientSize == new Size(width, height));
            }

            await OpenAsync(dialog => ResizeAsync(dialog, 900, 600));
            await OpenAsync(async dialog =>
            {
                Assert.Equal(new Size(900, 600), dialog.ClientSize);
                await ResizeAsync(dialog, 5000, 4000);
            });
            await OpenAsync(async dialog =>
            {
                var screen = driver.Window.Screens.Primary!;
                Assert.True(dialog.ClientSize.Width <= screen.WorkingArea.Width / screen.Scaling);
                Assert.True(dialog.ClientSize.Height <= screen.WorkingArea.Height / screen.Scaling);
                driver.ViewModel.SaveDialogSize(nameof(BranchCompareDialog), 10, 10, maximized: false);
            });
            await OpenAsync(dialog =>
            {
                Assert.Equal(new Size(dialog.MinWidth, dialog.MinHeight), dialog.ClientSize);
                return Task.CompletedTask;
            });

            var settings = File.ReadAllText(Path.Combine(HeadlessApp.ProfileFolder, "settings.json"));
            Assert.Contains("\"dialogWindows\"", settings, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Maximize_DoesNotReplaceTheNormalSize()
    {
        await app.RunAsync(async driver =>
        {
            var dialog = new KeyboardShortcutsDialog();
            var shown = dialog.ShowDialog(driver.Window);
            await driver.WaitForDialogAsync<KeyboardShortcutsDialog>();
            dialog.Width = 900;
            await driver.WaitForAsync(() => dialog.ClientSize.Width == 900);
            Dispatcher.UIThread.RunJobs();

            // Windows reports the new size before the new state.
            dialog.Resized += (_, _) =>
                Dispatcher.UIThread.Post(() => dialog.WindowState = WindowState.Maximized, DispatcherPriority.Send);
            dialog.Width = 1900;
            await driver.WaitForAsync(() => dialog.WindowState == WindowState.Maximized && dialog.ClientSize.Width == 1900);
            await driver.WaitForIdleAsync();
            Dispatcher.UIThread.RunJobs();
            dialog.Close();
            await shown;

            var saved = driver.ViewModel.DialogSize(nameof(KeyboardShortcutsDialog))!;
            Assert.Equal(900, saved.Width);
            Assert.True(saved.Maximized);
        });
    }

    [Fact]
    public async Task RestoredDialog_DoesNotOpenMaximizedAgain()
    {
        await app.RunAsync(async driver =>
        {
            driver.ViewModel.SaveDialogSize(nameof(KeyboardShortcutsDialog), 900, 600, maximized: true);
            var dialog = new KeyboardShortcutsDialog();
            var shown = dialog.ShowDialog(driver.Window);
            await driver.WaitForDialogAsync<KeyboardShortcutsDialog>();
            await driver.WaitForIdleAsync();
            dialog.WindowState = WindowState.Normal;
            Dispatcher.UIThread.RunJobs();
            dialog.Close();
            await shown;

            Assert.False(driver.ViewModel.DialogSize(nameof(KeyboardShortcutsDialog))!.Maximized);
        });
    }

    [Fact]
    public async Task TooLargeSavedSize_OpensOnTheScreen()
    {
        await app.RunAsync(async driver =>
        {
            driver.ViewModel.SaveDialogSize(nameof(KeyboardShortcutsDialog), 9999, 9999, maximized: false);
            var dialog = new KeyboardShortcutsDialog();
            var shown = dialog.ShowDialog(driver.Window);
            // Centered on its owner, a large window can start off the screen.
            dialog.Position = new PixelPoint(-720, -272);
            await driver.WaitForDialogAsync<KeyboardShortcutsDialog>();
            var screen = driver.Window.Screens.Primary!;
            await driver.WaitForAsync(
                () => screen.WorkingArea.Contains(dialog.Position),
                () => $"{dialog.Position} {dialog.ClientSize}");
            Dispatcher.UIThread.RunJobs();
            dialog.Close();
            await shown;

            Assert.Equal(9999, driver.ViewModel.DialogSize(nameof(KeyboardShortcutsDialog))!.Width);
        });
    }

    [Fact]
    public async Task ContentHeightDialog_KeepsTheSize_AndItsContentMinimum()
    {
        await app.RunAsync(async driver =>
        {
            async Task<(Size Size, double MinHeight)> ShowAsync(double extra)
            {
                var dialog = new WorktreeMetadataDialog(new WorktreeMetadata());
                var shown = dialog.ShowDialog<WorktreeMetadata?>(driver.Window);
                await driver.WaitForDialogAsync<WorktreeMetadataDialog>();
                dialog.UpdateLayout();
                await driver.WaitForAsync(() => dialog.ClientSize.Height == dialog.Height);
                await driver.WaitForIdleAsync();
                var result = (dialog.ClientSize, dialog.MinHeight);
                if (extra > 0)
                {
                    dialog.Width += extra;
                    dialog.Height += extra;
                    await driver.WaitForAsync(() => dialog.ClientSize == new Size(dialog.Width, dialog.Height));
                }

                Dispatcher.UIThread.RunJobs();
                dialog.Close();
                await shown;
                return result;
            }

            var first = await ShowAsync(extra: 100);
            var second = await ShowAsync(extra: 0);
            Assert.Equal(new Size(first.Size.Width + 100, first.Size.Height + 100), second.Size);
            Assert.Equal(first.MinHeight, second.MinHeight);
        });
    }
}
