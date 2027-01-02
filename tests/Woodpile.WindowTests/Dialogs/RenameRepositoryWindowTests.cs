using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RenameRepositoryWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task ClearedName_CanBeSaved()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.ViewModel.SetRepositoryDisplayName(tab.RepoPath, "Orders API");
            var dialog = await OpenDialogAsync(driver, tab);
            var box = dialog.GetVisualDescendants().OfType<TextBox>().Single();
            Assert.Equal("Orders API", box.Text);

            box.Text = string.Empty;
            WindowDriver.Press(dialog, PhysicalKey.Enter);

            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
            Assert.Equal(Path.GetFileName(repo.RepoPath), tab.Title);
        });
    }

    [Fact]
    public async Task Cancel_KeepsTheName()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.ViewModel.SetRepositoryDisplayName(tab.RepoPath, "Orders API");
            var dialog = await OpenDialogAsync(driver, tab);
            dialog.GetVisualDescendants().OfType<TextBox>().Single().Text = "Other";

            WindowDriver.Press(dialog, PhysicalKey.Escape);

            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
            Assert.Equal("Orders API", tab.Title);
        });
    }

    [Fact]
    public async Task WindowTitle_ShowsTheNewName()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var dialog = await OpenDialogAsync(driver, tab);
            dialog.GetVisualDescendants().OfType<TextBox>().Single().Text = "Orders API";

            WindowDriver.Press(dialog, PhysicalKey.Enter);

            await driver.WaitForAsync(() => driver.Window.Title == "Orders API — Woodpile", () => driver.Window.Title ?? "no title");
        });
    }

    private static async Task<TextPromptDialog> OpenDialogAsync(WindowDriver driver, RepoTabViewModel tab)
    {
        ListBoxItem? row = null;
        await driver.WaitForAsync(() => (row = driver.Window.GetVisualDescendants().OfType<ListBoxItem>()
            .FirstOrDefault(item => ReferenceEquals(item.DataContext, tab))) is { Bounds.Width: > 0 });
        row!.RaiseEvent(new ContextRequestedEventArgs());
        MenuItem? rename = null;
        await driver.WaitForAsync(() => (rename = driver.Window.GetVisualDescendants().OfType<MenuItem>()
            .FirstOrDefault(item => Equals(item.Header, "Rename repository…"))) is { Bounds.Width: > 0 });
        rename!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        return await driver.WaitForDialogAsync<TextPromptDialog>();
    }
}
