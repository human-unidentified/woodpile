using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RecentRepositoriesWindowTests(HeadlessApp app)
{
    private static readonly RawInputModifiers Chord = WindowDriver.PlatformModifier | RawInputModifiers.Shift;

    [Fact]
    public async Task Shortcut_OpensTheWindowWithFocusInSearch()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);

            var dialog = await OpenDialogAsync(driver);

            var search = dialog.GetVisualDescendants().OfType<TextBox>().Single();
            await driver.WaitForAsync(() => search.IsFocused);
            Assert.Equal(0, ListOf(dialog).SelectedIndex);
            await CloseAsync(driver, dialog);
        });
    }

    [Fact]
    public async Task SearchAndEnter_OpensTheMatch()
    {
        using var first = HistoryRepo.Create(1);
        using var second = HistoryRepo.Create(2);
        await app.RunAsync(async driver =>
        {
            await SeedAsync(driver, first, second);
            var dialog = await OpenDialogAsync(driver);

            dialog.GetVisualDescendants().OfType<TextBox>().Single().Text = "orders";
            Assert.Equal(1, ListOf(dialog).ItemCount);
            WindowDriver.Press(dialog, PhysicalKey.Enter);

            await driver.WaitForAsync(() => driver.ViewModel.ActiveTab is { Title: "Orders API", FirstLoad.IsCompleted: true });
        });
    }

    [Fact]
    public async Task ArrowDown_MovesTheSelection()
    {
        using var first = HistoryRepo.Create(1);
        using var second = HistoryRepo.Create(2);
        await app.RunAsync(async driver =>
        {
            await SeedAsync(driver, first, second);
            var dialog = await OpenDialogAsync(driver);
            var list = ListOf(dialog);

            WindowDriver.Press(dialog, PhysicalKey.ArrowDown);
            Assert.Equal(1, list.SelectedIndex);
            WindowDriver.Press(dialog, PhysicalKey.ArrowDown);
            Assert.Equal(1, list.SelectedIndex);
            WindowDriver.Press(dialog, PhysicalKey.ArrowUp);
            Assert.Equal(0, list.SelectedIndex);
            await CloseAsync(driver, dialog);
        });
    }

    [Fact]
    public async Task DeleteInTheSearchBox_KeepsTheRow()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            await SeedAsync(driver, repo);
            var dialog = await OpenDialogAsync(driver);

            WindowDriver.Press(dialog, PhysicalKey.Delete);

            Assert.Equal(1, ListOf(dialog).ItemCount);
            Assert.Single(driver.ViewModel.RecentRepositories);
            await CloseAsync(driver, dialog);
        });
    }

    [Fact]
    public async Task DeleteInTheList_RemovesTheRowAndKeepsTheFocus()
    {
        using var first = HistoryRepo.Create(1);
        using var second = HistoryRepo.Create(2);
        await app.RunAsync(async driver =>
        {
            await SeedAsync(driver, first, second);
            var dialog = await OpenDialogAsync(driver);
            var list = ListOf(dialog);
            var row = Assert.IsType<ListBoxItem>(list.SelectedItem);
            row.Focus();
            await driver.WaitForAsync(() => row.IsFocused);

            WindowDriver.Press(dialog, PhysicalKey.Delete);

            Assert.Equal(1, list.ItemCount);
            Assert.Single(driver.ViewModel.RecentRepositories);
            await driver.WaitForAsync(() => list.IsKeyboardFocusWithin);
            await CloseAsync(driver, dialog);
        });
    }

    [Fact]
    public async Task EnterInTheList_OpensTheRow()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            await SeedAsync(driver, repo);
            var dialog = await OpenDialogAsync(driver);
            var row = Assert.IsType<ListBoxItem>(ListOf(dialog).SelectedItem);
            row.Focus();
            await driver.WaitForAsync(() => row.IsFocused);

            WindowDriver.Press(dialog, PhysicalKey.Enter);

            await driver.WaitForAsync(() => driver.ViewModel.ActiveTab is { FirstLoad.IsCompleted: true });
        });
    }

    [Fact]
    public async Task DoubleClickOnARow_OpensIt()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            await SeedAsync(driver, repo);
            var dialog = await OpenDialogAsync(driver);
            var row = Assert.IsType<ListBoxItem>(ListOf(dialog).SelectedItem);
            await driver.WaitForAsync(() => row is { Bounds.Width: > 0 });

            // The second press opens the row and closes the dialog, so the last release has no window.
            var point = WindowDriver.CenterOf(row);
            dialog.MouseMove(point);
            dialog.MouseDown(point, MouseButton.Left);
            dialog.MouseUp(point, MouseButton.Left);
            dialog.MouseDown(point, MouseButton.Left);

            await driver.WaitForAsync(() => driver.ViewModel.ActiveTab is { FirstLoad.IsCompleted: true });
        });
    }

    [Fact]
    public async Task RemoveButton_RemovesTheRow()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            await SeedAsync(driver, repo);
            var dialog = await OpenDialogAsync(driver);
            var remove = ButtonWith(dialog, "Remove from list");
            var open = ButtonWith(dialog, "Open");
            await driver.WaitForAsync(() => remove is { Bounds.Width: > 0 });

            WindowDriver.Click(remove);

            Assert.Equal(0, ListOf(dialog).ItemCount);
            Assert.Empty(driver.ViewModel.RecentRepositories);
            Assert.False(remove.IsEffectivelyEnabled);
            Assert.False(open.IsEffectivelyEnabled);
            await CloseAsync(driver, dialog);
        });
    }

    [Fact]
    public async Task Shortcut_WorksWhileProgressIsShown()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var run = driver.ViewModel.Operations.RunAsync(tab, ProgressTitle.Pull, (_, _) => gate.Task);
            var cancel = driver.Find<Button>("ProgressCancelButton");
            await driver.WaitForAsync(() => cancel.IsFocused);

            var dialog = await OpenDialogAsync(driver);

            await CloseAsync(driver, dialog);
            gate.SetResult(null);
            await run;
        });
    }

    [Fact]
    public async Task Branch_AppearsInTheRow()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            await SeedAsync(driver, repo);

            var dialog = await OpenDialogAsync(driver);

            var list = ListOf(dialog);
            await driver.WaitForAsync(() => list.GetVisualDescendants().OfType<TextBlock>()
                .Any(text => text is { Text: "main", IsVisible: true }));
            var row = Assert.IsType<ListBoxItem>(list.SelectedItem);
            Assert.Contains(", main, ", AutomationProperties.GetName(row));
            dialog.GetVisualDescendants().OfType<TextBox>().Single().Text = "orders";
            Assert.Contains(", main, ", AutomationProperties.GetName(Assert.IsType<ListBoxItem>(list.SelectedItem)));
            await CloseAsync(driver, dialog);
        });
    }

    [Fact]
    public async Task SlowBranch_DoesNotBlockOpen()
    {
        using var repo = HistoryRepo.Create(1);
        using var release = new ManualResetEventSlim();
        await app.RunAsync(async driver =>
        {
            await SeedAsync(driver, repo);
            driver.ViewModel.ReadBranch = _ =>
            {
                release.Wait(CancellationToken.None);
                return "main";
            };
            try
            {
                var dialog = await OpenDialogAsync(driver);

                WindowDriver.Press(dialog, PhysicalKey.Enter);

                await driver.WaitForAsync(() => driver.ViewModel.ActiveTab is { FirstLoad.IsCompleted: true });
            }
            finally
            {
                release.Set();
            }
        });
    }

    // Each closed tab goes to the top of the list, so the last repository is the first row.
    private static async Task SeedAsync(WindowDriver driver, params Woodpile.Tests.Fixtures.TempRepo[] repos)
    {
        foreach (var repo in repos)
        {
            var tab = await driver.OpenAsync(repo, commits: repo == repos[0] ? 1 : 2);
            if (repo == repos[^1])
            {
                driver.ViewModel.SetRepositoryDisplayName(tab.RepoPath, "Orders API");
            }

            await driver.WaitForIdleAsync();
            driver.ViewModel.CloseTab(tab);
        }

        await driver.WaitForAsync(() => driver.Window.IsActive);
    }

    private static async Task<RecentRepositoriesDialog> OpenDialogAsync(WindowDriver driver)
    {
        driver.Press(PhysicalKey.O, Chord);
        return await driver.WaitForDialogAsync<RecentRepositoriesDialog>();
    }

    private static async Task CloseAsync(WindowDriver driver, Window dialog)
    {
        WindowDriver.Press(dialog, PhysicalKey.Escape);
        await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
    }

    private static ListBox ListOf(Window dialog) => dialog.GetVisualDescendants().OfType<ListBox>().Single();

    private static Button ButtonWith(Window dialog, string content) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, content));
}
