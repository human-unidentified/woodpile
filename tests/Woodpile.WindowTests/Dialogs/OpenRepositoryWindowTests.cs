using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class OpenRepositoryWindowTests(HeadlessApp app)
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "woodpile-no-such-folder");

    [Theory]
    [InlineData(PhysicalKey.T)]
    [InlineData(PhysicalKey.O)]
    public async Task Shortcut_OpensTheDialogWithFocusInFolder(PhysicalKey key) =>
        await app.RunAsync(async driver =>
        {
            var dialog = await OpenDialogAsync(driver, key);

            var folder = FolderOf(dialog);
            await driver.WaitForAsync(() => folder.IsFocused);
            Assert.False(OpenOf(dialog).IsEffectivelyEnabled);
            Assert.DoesNotContain("Enter a full path.", TextsOf(dialog));
            await CloseAsync(driver, dialog);
        });

    [Theory]
    [InlineData(PhysicalKey.T)]
    [InlineData(PhysicalKey.O)]
    public async Task Shortcut_WorksWhileProgressIsShown(PhysicalKey key)
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var gate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var run = driver.ViewModel.Operations.RunAsync(tab, ProgressTitle.Pull, (_, _) => gate.Task);
            var cancel = driver.Find<Button>("ProgressCancelButton");
            await driver.WaitForAsync(() => cancel.IsFocused);

            var dialog = await OpenDialogAsync(driver, key);

            await CloseAsync(driver, dialog);
            gate.SetResult(null);
            await run;
        });
    }

    [Fact]
    public async Task RelativePath_DisablesOpen() =>
        await app.RunAsync(async driver =>
        {
            var dialog = await OpenDialogAsync(driver);

            FolderOf(dialog).Text = "orders";

            Assert.False(OpenOf(dialog).IsEffectivelyEnabled);
            Assert.Contains("Enter a full path.", TextsOf(dialog));
            await CloseAsync(driver, dialog);
        });

    [Fact]
    public async Task QuotedPath_IsAccepted()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var dialog = await OpenDialogAsync(driver);
            FolderOf(dialog).Text = $"\"{repo.RepoPath}\"";
            Assert.True(OpenOf(dialog).IsEffectivelyEnabled);

            WindowDriver.Press(dialog, PhysicalKey.Enter);

            await driver.WaitForAsync(() => driver.ViewModel.ActiveTab is { FirstLoad.IsCompleted: true });
            Assert.Equal(repo.RepoPath, driver.Tab.RepoPath);
        });
    }

    [Fact]
    public async Task SavedName_AppearsForAKnownFolder() =>
        await app.RunAsync(async driver =>
        {
            driver.ViewModel.SetRepositoryDisplayName(Folder, "Orders API");
            var dialog = await OpenDialogAsync(driver);

            FolderOf(dialog).Text = Folder;

            Assert.Equal("Orders API", NameOf(dialog).Text);
            FolderOf(dialog).Text = Folder + "-other";
            Assert.Equal(string.Empty, NameOf(dialog).Text);
            await CloseAsync(driver, dialog);
        });

    [Fact]
    public async Task EditedName_IsNotReplacedByAnotherFolder() =>
        await app.RunAsync(async driver =>
        {
            driver.ViewModel.SetRepositoryDisplayName(Folder, "Orders API");
            var dialog = await OpenDialogAsync(driver);

            NameOf(dialog).Text = "api";
            FolderOf(dialog).Text = Folder;

            Assert.Equal("api", NameOf(dialog).Text);
            await CloseAsync(driver, dialog);
        });

    private static async Task<OpenRepositoryDialog> OpenDialogAsync(WindowDriver driver, PhysicalKey key = PhysicalKey.T)
    {
        await driver.WaitForAsync(() => driver.Window.IsActive);
        driver.Press(key, WindowDriver.PlatformModifier);
        return await driver.WaitForDialogAsync<OpenRepositoryDialog>();
    }

    private static async Task CloseAsync(WindowDriver driver, Window dialog)
    {
        WindowDriver.Press(dialog, PhysicalKey.Escape);
        await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
    }

    private static TextBox FolderOf(Window dialog) => dialog.GetVisualDescendants().OfType<TextBox>().First();

    private static TextBox NameOf(Window dialog) => dialog.GetVisualDescendants().OfType<TextBox>().Last();

    private static Button OpenOf(Window dialog) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Open"));

    private static IEnumerable<string?> TextsOf(Window dialog) =>
        dialog.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsVisible).Select(text => text.Text);
}
