using Avalonia.Controls;
using Avalonia.Input;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ChangesWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Space_StagesTheFile_AndMovesTheFocusToTheNextFile()
    {
        using var repo = CreateRepoWithChanges();
        await app.RunAsync(async driver =>
        {
            await OpenChangesAsync(driver, repo);
            WindowDriver.Click(UnstagedRow(driver, "b.txt"));

            driver.Press(PhysicalKey.Space);

            await driver.WaitForAsync(
                () => FocusedFile(driver) is { IsStaged: false, Path: "c.txt" },
                () => $"the focus is on {FocusedFile(driver)?.Path ?? FocusedElement(driver)}");
            Assert.Equal("b.txt", StagedFiles(repo));
        });
    }

    [Fact]
    public async Task DiscardDialog_HasTheFocusOnCancel_AndEnterKeepsTheFile()
    {
        using var repo = CreateRepoWithChanges();
        await app.RunAsync(async driver =>
        {
            await OpenChangesAsync(driver, repo);
            WindowDriver.Click(UnstagedRow(driver, "a.txt"));
            driver.Press(PhysicalKey.Delete);
            var dialog = await driver.WaitForDialogAsync<ConfirmDialog>();
            Assert.Equal("Discard changes", dialog.Title);
            Assert.Equal("Cancel", (dialog.FocusManager!.GetFocusedElement() as Button)?.Content);

            WindowDriver.Press(dialog, PhysicalKey.Enter);
            await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);

            // The commands of a repository run one after another. When this one is done, a discard is done too.
            WindowDriver.Click(UnstagedRow(driver, "b.txt"));
            driver.Press(PhysicalKey.Space);
            await driver.WaitForAsync(() => driver.Tab.StagedChanges.Any(file => file.Path == "b.txt"));
            Assert.Equal("changed", File.ReadAllText(Path.Combine(repo.RepoPath, "a.txt")));
        });
    }

    private static TempRepo CreateRepoWithChanges()
    {
        var repo = new TempRepo();
        string[] files = ["a.txt", "b.txt", "c.txt"];
        foreach (var file in files)
        {
            repo.WriteFile(file, "first");
        }

        repo.Commit("Add files");
        foreach (var file in files)
        {
            repo.WriteFile(file, "changed");
        }

        return repo;
    }

    private static async Task OpenChangesAsync(WindowDriver driver, TempRepo repo)
    {
        var tab = await driver.OpenAsync(repo, commits: 1);
        driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
        await driver.WaitForAsync(
            () => tab.IsChangesView && UnstagedList(driver).GetRealizedContainers().Count() == 3,
            () => $"{tab.UnstagedChanges.Count} unstaged files");
    }

    private static ListBox UnstagedList(WindowDriver driver) => driver.Find<ListBox>("UnstagedChangesList");

    private static Control UnstagedRow(WindowDriver driver, string path) =>
        UnstagedList(driver).GetRealizedContainers().Single(row => row.DataContext is ChangeFileRow { File.Path: var file } && file == path);

    private static object? FocusedElement(WindowDriver driver) => driver.Window.FocusManager!.GetFocusedElement();

    private static FileChangeItem? FocusedFile(WindowDriver driver) =>
        ((FocusedElement(driver) as Control)?.DataContext as ChangeFileRow)?.File;

    private static string StagedFiles(TempRepo repo) => repo.Run("diff", "--cached", "--name-only").StandardOutput.Trim();
}
