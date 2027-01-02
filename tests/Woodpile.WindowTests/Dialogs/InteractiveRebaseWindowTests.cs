using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class InteractiveRebaseWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Keys_ChangeThePlanAndKeepTheFocus()
    {
        using var repo = HistoryRepo.Create(4);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 4);
            var (dialog, viewModel) = await OpenDialogAsync(driver);
            var list = ListOf(dialog);
            var newest = viewModel.Items[0].Row.Commits[0].Sha;

            WindowDriver.Press(dialog, PhysicalKey.ArrowDown, RawInputModifiers.Alt);
            Assert.Equal(newest, viewModel.Items[1].Row.Commits[0].Sha);
            Assert.Equal(1, list.SelectedIndex);
            Assert.True(list.IsKeyboardFocusWithin);

            WindowDriver.Press(dialog, PhysicalKey.S);
            Assert.Equal(3, list.ItemCount);
            WindowDriver.Press(dialog, PhysicalKey.ArrowRight);
            Assert.Equal(5, list.ItemCount);
            WindowDriver.Press(dialog, PhysicalKey.Enter);
            Assert.Equal(3, list.ItemCount);
            Assert.True(dialog.IsVisible);

            WindowDriver.Press(dialog, PhysicalKey.Delete);
            Assert.Equal("2 deleted", viewModel.Summary);
            WindowDriver.Press(dialog, PhysicalKey.Delete);
            Assert.Equal("1 moved · 1 squashed", viewModel.Summary);

            viewModel.Reset();
            Assert.Equal(4, list.ItemCount);
            dialog.Close();
            await driver.WaitForAsync(() => !dialog.IsVisible);
        });
    }

    [Fact]
    public async Task Keys_TakeOutAndUndo()
    {
        using var repo = HistoryRepo.Create(4);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 4);
            var (dialog, viewModel) = await OpenDialogAsync(driver);
            var list = ListOf(dialog);

            WindowDriver.Press(dialog, PhysicalKey.S);
            WindowDriver.Press(dialog, PhysicalKey.ArrowRight);
            WindowDriver.Press(dialog, PhysicalKey.ArrowDown);
            WindowDriver.Press(dialog, PhysicalKey.U);
            Assert.Equal(4, list.ItemCount);
            Assert.Equal(0, list.SelectedIndex);
            Assert.True(list.IsKeyboardFocusWithin);

            WindowDriver.Press(dialog, PhysicalKey.Z, RawInputModifiers.Control);
            Assert.Equal(5, list.ItemCount);
            Assert.Equal("1 squashed", viewModel.Summary);
            Assert.True(list.IsKeyboardFocusWithin);

            viewModel.Reset();
            dialog.Close();
            await driver.WaitForAsync(() => !dialog.IsVisible);
        });
    }

    [Fact]
    public async Task Escape_WithChanges_AsksAndKeepsThePlan()
    {
        using var repo = HistoryRepo.Create(3);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 3);
            var (dialog, viewModel) = await OpenDialogAsync(driver);
            viewModel.Squash();

            WindowDriver.Press(dialog, PhysicalKey.Escape);
            var question = await QuestionOfAsync(driver, dialog);
            WindowDriver.Press(question, PhysicalKey.Enter);
            await driver.WaitForAsync(() => !question.IsVisible);
            Assert.True(dialog.IsVisible);
            Assert.Equal("1 squashed", viewModel.Summary);

            WindowDriver.Press(dialog, PhysicalKey.Escape);
            question = await QuestionOfAsync(driver, dialog);
            ButtonOf(question, "Discard").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await driver.WaitForAsync(() => !dialog.IsVisible);
        });
    }

    [Fact]
    public async Task Rebase_WithDeletedCommit_AsksAndReturnsThePlan()
    {
        using var repo = HistoryRepo.Create(4);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 4);
            var range = await new RebaseRangeReader(repo.Runner).ReadDefaultAsync(repo.RepoPath);
            using var viewModel = driver.ViewModel.CreateInteractiveRebaseViewModel(driver.Tab, range);
            var dialog = new InteractiveRebaseDialog(viewModel);
            var result = dialog.ShowDialog<RebasePlan?>(driver.Window);
            await driver.WaitForAsync(() => ListOf(dialog).IsKeyboardFocusWithin && viewModel.Details.CommitFileRows is { Count: > 0 });
            Assert.False(ButtonOf(dialog, "Rebase").IsEnabled);

            WindowDriver.Press(dialog, PhysicalKey.Delete);
            ButtonOf(dialog, "Rebase").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var question = await QuestionOfAsync(driver, dialog);
            ButtonOf(question, "Rebase").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            var plan = await result;
            Assert.Equal(
                [RebaseAction.Pick, RebaseAction.Pick, RebaseAction.Pick, RebaseAction.Drop],
                plan!.Steps.Select(step => step.Action));
        });
    }

    // The driver looks only for windows of the main window.
    private static async Task<ConfirmDialog> QuestionOfAsync(WindowDriver driver, Window dialog)
    {
        await driver.WaitForAsync(() => dialog.OwnedWindows.OfType<ConfirmDialog>().Any(window => window.IsVisible));
        return dialog.OwnedWindows.OfType<ConfirmDialog>().Single();
    }

    private static async Task<(InteractiveRebaseDialog Dialog, InteractiveRebaseViewModel ViewModel)> OpenDialogAsync(WindowDriver driver)
    {
        _ = driver.ViewModel.Rewrite.RebaseInteractivelyAsync(driver.Tab, null);
        var dialog = await driver.WaitForDialogAsync<InteractiveRebaseDialog>();
        var view = dialog.GetVisualDescendants().OfType<InteractiveRebaseView>().Single();
        await driver.WaitForAsync(() => ListOf(dialog).IsKeyboardFocusWithin);
        return (dialog, (InteractiveRebaseViewModel)view.DataContext!);
    }

    private static ListBox ListOf(Window dialog) =>
        dialog.GetVisualDescendants().OfType<ListBox>().First(list => list.Name == "RowsList");

    private static Button ButtonOf(Window dialog, string text) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == text);
}
