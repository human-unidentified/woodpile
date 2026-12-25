using Avalonia.Controls;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SingleInstanceWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task MessageWithAFolder_OpensTheTabAndMakesItActive()
    {
        using var first = HistoryRepo.Create(1);
        using var second = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(first, commits: 1);

            var unknown = await driver.Window.HandleSingleInstanceMessageAsync("something-else", CancellationToken.None);
            Assert.Null(unknown);
            Assert.Single(driver.ViewModel.Tabs);

            var answer = await driver.Window.HandleSingleInstanceMessageAsync(
                "open\0" + second.RepoPath, CancellationToken.None);
            Assert.Equal("ok", answer);

            await driver.WaitForAsync(() => driver.ViewModel.Tabs.Count == 2);
            await driver.WaitForAsync(() => SamePath(driver.ViewModel.ActiveTab?.RepoPath, second.RepoPath));
        });
    }

    [Fact]
    public async Task MinimizedMaximizedWindow_MessageReturnsItMaximized()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            driver.Window.WindowState = WindowState.Maximized;
            await driver.WaitForAsync(() => driver.Window.WindowState == WindowState.Maximized);
            driver.Window.WindowState = WindowState.Minimized;
            await driver.WaitForAsync(() => driver.Window.WindowState == WindowState.Minimized);

            var answer = await driver.Window.HandleSingleInstanceMessageAsync("activate", CancellationToken.None);

            Assert.Equal("ok", answer);
            await driver.WaitForAsync(() => driver.Window.WindowState == WindowState.Maximized);
            await driver.WaitForAsync(() => driver.Window.IsActive);
        });
    }

    [Fact]
    public async Task OpenDialog_MessageOpensTheFolderOnlyAfterTheDialogCloses()
    {
        using var first = HistoryRepo.Create(1);
        using var second = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(first, commits: 1);
            var dialog = new ErrorDialog("Test", "A dialog is open.");
            var shown = dialog.ShowDialog(driver.Window);
            await driver.WaitForDialogAsync<ErrorDialog>();

            var answer = await driver.Window.HandleSingleInstanceMessageAsync(
                "open\0" + second.RepoPath, CancellationToken.None);
            Assert.Equal("ok", answer);
            Assert.Single(driver.ViewModel.Tabs);

            dialog.Close();
            await shown;
            await driver.WaitForAsync(() => driver.ViewModel.Tabs.Count == 2);
            await driver.WaitForAsync(() => SamePath(driver.ViewModel.ActiveTab?.RepoPath, second.RepoPath));
        });
    }

    [Fact]
    public async Task MessageAfterTheWindowClosed_AnswersNull()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            driver.Close();

            var answer = await driver.Window.HandleSingleInstanceMessageAsync("activate", CancellationToken.None);

            Assert.Null(answer);
        });
    }

    private static bool SamePath(string? actual, string expected) =>
        actual is not null
        && string.Equals(Path.GetFullPath(actual), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase);
}
