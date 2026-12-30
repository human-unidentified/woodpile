using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.Views;
using Woodpile.Git.Blame;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ShortcutFocusWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task FindMenu_UsesTheFocusedDiffAndThenHistory()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        repo.WriteFile("a.txt", "two\n");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.ShowWorkspace(changes: true);
            await driver.WaitForAsync(() => tab.UnstagedChanges.Count == 1);
            tab.SetSelectedChanges([tab.UnstagedChanges[0]], tab.UnstagedChanges[0]);
            var diff = driver.Find<DiffViewControl>("ChangesDiffView");
            await driver.WaitForAsync(() => diff.HasDrawnItsLines);
            var canvas = diff.GetVisualDescendants().OfType<Control>().Single(c => c.GetType().Name == "DiffCanvas");
            canvas.Focus();
            await driver.WaitForAsync(() => canvas.IsFocused);

            var menu = driver.Find<Menu>("MainMenu");
            var viewMenu = menu.GetLogicalDescendants().OfType<MenuItem>().Single(item => Equals(item.Header, "_View"));
            var find = menu.GetLogicalDescendants().OfType<MenuItem>().Single(item => Equals(item.Header, "_Find…"));
            WindowDriver.Click(viewMenu);
            find.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            var bar = diff.GetVisualDescendants().OfType<DiffFindBar>().Single();
            await driver.WaitForAsync(() => bar.IsVisible && bar.FindControl<TextBox>("FindBox")!.IsFocused);
            Assert.True(tab.IsChangesView);

            driver.Press(PhysicalKey.Escape);
            Assert.False(bar.IsVisible);
            canvas.Focus();
            await driver.WaitForAsync(() => canvas.IsFocused);
            driver.Press(PhysicalKey.F10);
            find.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await driver.WaitForAsync(() => bar.IsVisible && bar.FindControl<TextBox>("FindBox")!.IsFocused);
            driver.Press(PhysicalKey.Escape);
            tab.ShowWorkspace(changes: false);
            var search = driver.Find<TextBox>("SearchBox");
            search.Focus();
            await driver.WaitForAsync(() => search.IsFocused);
            find.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.True(search.IsFocused);
            Assert.False(tab.IsChangesView);
        });
    }

    [Fact]
    public async Task FindMenu_UsesBlameAndLocalEscapeClosesOnlySearch()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            await tab.OpenBlameAsync(new BlameTarget("a.txt"));
            var blame = driver.Find<BlameView>("BlameHost");
            await driver.WaitForAsync(() => blame.IsEffectivelyVisible);
            var menu = driver.Find<Menu>("MainMenu");
            var find = menu.GetLogicalDescendants().OfType<MenuItem>().Single(item => Equals(item.Header, "_Find…"));
            find.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var box = blame.FindControl<TextBox>("FindBox")!;
            await driver.WaitForAsync(() => box.IsFocused);
            Assert.True(tab.IsBlameView);
            driver.Press(PhysicalKey.Escape);
            Assert.True(tab.IsBlameView);
            Assert.False(tab.Blame.IsFindVisible);
        });
    }

    [Fact]
    public async Task TextFieldKeys_DoNotToggleOffLayoutDetails_AndSearchEscapeStillClears()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            driver.Press(PhysicalKey.Digit3, WindowDriver.PlatformModifier);
            var search = driver.Find<TextBox>("SearchBox");
            search.Focus();
            await driver.WaitForAsync(() => search.IsFocused);
            var details = driver.Find<Border>("DetailsBorder");
            Assert.False(details.IsVisible);
            driver.Press(PhysicalKey.Enter);
            Assert.False(details.IsVisible);
            search.Text = "not found";
            driver.Press(PhysicalKey.Escape);
            Assert.Equal(string.Empty, search.Text);
            Assert.False(details.IsVisible);

            var history = new HistoryView(driver);
            await driver.WaitForAsync(() => history.Rows.Count > 0);
            WindowDriver.Click(history.Rows[0], times: 2);
            await driver.WaitForAsync(() => details.IsVisible);
            var input = new TextBox();
            driver.Find<Grid>("WorkspaceGrid").Children.Add(input);
            input.Focus();
            await driver.WaitForAsync(() => input.IsFocused);
            driver.Press(PhysicalKey.Escape);
            Assert.True(details.IsVisible);
        });
    }

    [Fact]
    public async Task EscapeInTextField_DoesNotCloseFileHistoryOrBlame()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            await tab.FileHistory.OpenAsync("a.txt");
            await driver.WaitForAsync(() => tab.IsFileHistoryView);
            var input = new TextBox();
            driver.Find<Grid>("WorkspaceGrid").Children.Add(input);
            input.Focus();
            await driver.WaitForAsync(() => input.IsFocused);
            driver.Press(PhysicalKey.Escape);
            Assert.True(tab.IsFileHistoryView);

            tab.FileHistory.Close();
            await tab.OpenBlameAsync(new BlameTarget("a.txt"));
            input.Focus();
            await driver.WaitForAsync(() => input.IsFocused);
            driver.Press(PhysicalKey.Escape);
            Assert.True(tab.IsBlameView);
        });
    }

    [Fact]
    public async Task EscapeInSidebarFilter_StillClearsTheFilter()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var filter = driver.Find<TextBox>("SidebarFilterBox");
            filter.Focus();
            await driver.WaitForAsync(() => filter.IsFocused);
            filter.Text = "example";
            driver.Press(PhysicalKey.Escape);
            Assert.Equal(string.Empty, filter.Text);
            Assert.Equal(string.Empty, tab.SidebarFilter);
        });
    }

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
