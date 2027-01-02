using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;
using static Woodpile.WindowTests.CommitWindowTests;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CommitWindowMenuTests(HeadlessApp app)
{
    private static readonly string[] FileItems =
        ["Open", "Copy path", "File history at this commit in Browse files", "External diff"];

    [Theory]
    [InlineData(PhysicalKey.ContextMenu, RawInputModifiers.None)]
    [InlineData(PhysicalKey.F10, RawInputModifiers.Shift)]
    public async Task MenuKey_OnAFile_ShowsTheFileActions(PhysicalKey key, RawInputModifiers modifiers)
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var window = await OpenFocusedAsync(driver, repo);

            WindowDriver.Press(window, key, modifiers);

            await driver.WaitForAsync(() => Items(window).Count > 0);
            Assert.Equal(FileItems, Items(window).Select(item => (string)item.Header!));
            Assert.All(Items(window), item => Assert.True(item.IsEnabled, (string)item.Header!));
        });
    }

    [Fact]
    public async Task Menu_OnADeletedFile_DisablesOpen()
    {
        using var repo = CreateRepo();
        File.Delete(Path.Combine(repo.RepoPath, "a.txt"));
        repo.Run("commit", "-am", "Delete a file");
        await app.RunAsync(async driver =>
        {
            var window = await OpenFocusedAsync(driver, repo, commits: 3);

            window.FindControl<ListBox>("FilesList")!.RaiseEvent(new ContextRequestedEventArgs());

            await driver.WaitForAsync(() => Items(window).Count > 0);
            Assert.False(Items(window).Single(item => Equals(item.Header, "Open")).IsEnabled);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Menu_OnSeveralFilesOrAFolder_OnlyCopiesPaths(bool folder)
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var window = await OpenFocusedAsync(driver, repo);
            var files = window.FindControl<ListBox>("FilesList")!;
            if (folder)
            {
                files.SelectedItem = files.Items.OfType<FileFolderRow>().Single();
            }
            else
            {
                files.SelectAll();
            }

            files.RaiseEvent(new ContextRequestedEventArgs());

            await driver.WaitForAsync(() => Items(window).Count > 0);
            Assert.Equal(
                ["Open", "Copy paths", "File history at this commit in Browse files", "External diff"],
                Items(window).Select(item => (string)item.Header!));
            Assert.Equal("Copy paths", Assert.Single(Items(window), item => item.IsEnabled).Header);
        });
    }

    [Fact]
    public async Task CtrlD_WithNoDiffTool_OpensItsSettings()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var window = await OpenFocusedAsync(driver, repo);

            WindowDriver.Press(window, PhysicalKey.D, WindowDriver.PlatformModifier);

            var settings = await driver.WaitForDialogAsync<SettingsDialog>();
            settings.Close();
        });
    }

    private static List<MenuItem> Items(Window window) =>
        window.GetVisualDescendants().OfType<MenuItem>().Where(item => item.Bounds.Width > 0).ToList();

    private static async Task<CommitWindow> OpenFocusedAsync(WindowDriver driver, TempRepo repo, int commits = 2)
    {
        var tab = await driver.OpenAsync(repo, commits);
        var window = await OpenAsync(driver, tab, Row(tab, 0));
        await driver.WaitForAsync(() => window.FocusManager!.GetFocusedElement() is ListBoxItem);
        return window;
    }

    private static TempRepo CreateRepo()
    {
        var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile(Path.Combine("folder", "inner.txt"), "one\n");
        repo.Commit("Base");
        repo.WriteFile("a.txt", "two\n");
        repo.WriteFile(Path.Combine("folder", "inner.txt"), "two\n");
        repo.Commit("Change the files");
        return repo;
    }
}
