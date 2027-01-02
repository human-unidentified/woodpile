using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Platform.Shell;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class HardResetWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Question_NamesTheUntrackedFile_AndEnterCancels(bool confirm)
    {
        using var repo = CreateRepo();
        repo.WriteFile("file.txt", "edited");
        repo.WriteFile("notes.txt", "mine");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 3);
            var dialog = await OpenQuestionAsync(driver);

            var texts = TextsOf(dialog);
            Assert.Equal(["notes.txt (untracked)", "file.txt"], texts.Where(text => text is "file.txt" || text.StartsWith("notes.txt", StringComparison.Ordinal)));
            Assert.Contains(
                $"1 of the files below is not in git, so Woodpile moves it to the {PlatformShell.TrashName} before the reset. Your edits in the other file will be lost for ever. A backup ref keeps the current commit.",
                texts);
            var focused = dialog.FocusManager!.GetFocusedElement() as Button;
            Assert.Equal("Cancel", focused?.Content);
            Assert.True(focused!.IsDefault);
            Assert.Contains(":focus-visible", focused.Classes);

            if (confirm)
            {
                WindowDriver.ClickAtOnce(ButtonOf(dialog, "Reset"));
                await driver.WaitForAsync(() => app.Bin.Files.Count == 1 && File.Exists(Path.Combine(repo.RepoPath, "notes.txt")));
                await driver.WaitForIdleAsync();
                Assert.Equal("committed", ReadFile(repo));
                Assert.Equal("mine", app.Bin.Files["notes.txt"]);
            }
            else
            {
                WindowDriver.Press(dialog, PhysicalKey.Enter);
                await driver.WaitForAsync(() => !dialog.IsVisible && driver.Window.OwnedWindows.Count == 0);
                await driver.WaitForIdleAsync();
                Assert.Equal("mine", ReadFile(repo));
                Assert.Empty(app.Bin.Files);
            }
        });
    }

    [Fact]
    public async Task FileThatAppearsDuringTheQuestion_StopsTheReset()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            var dialog = await OpenQuestionAsync(driver);
            repo.WriteFile("notes.txt", "mine");

            WindowDriver.ClickAtOnce(ButtonOf(dialog, "Reset"));

            await driver.WaitForAsync(() => tab.Progress.Title.Contains("failed", StringComparison.OrdinalIgnoreCase), () => tab.Progress.Title);
            Assert.Equal("mine", ReadFile(repo));
            Assert.Empty(app.Bin.Files);
        });
    }

    /// <summary>The commit in the middle has notes.txt.</summary>
    private static TempRepo CreateRepo() =>
        RepoStart.Create("hard-reset", repo =>
        {
            HistoryRepo.Fill(repo, 1);
            repo.WriteFile("notes.txt", "committed");
            repo.Commit("Add notes");
            repo.Run("rm", "--quiet", "notes.txt");
            repo.Run("commit", "--quiet", "-m", "Remove notes");
        });

    private static async Task<ConfirmDialog> OpenQuestionAsync(WindowDriver driver)
    {
        var list = driver.Find<ListBox>("HistoryList");
        await driver.WaitForAsync(() => list.GetRealizedContainers().Count(IsTarget) == 1);
        WindowDriver.Click(list.GetRealizedContainers().Single(IsTarget));
        await driver.WaitForAsync(() => driver.Tab.CommitDetails.SelectedCommit?.Subject == "Add notes");
        list.RaiseEvent(new ContextRequestedEventArgs());
        MenuItem? Submenu() => driver.Window.GetVisualDescendants().OfType<MenuItem>()
            .SingleOrDefault(item => Equals(item.Header, "Reset main to here"));
        await driver.WaitForAsync(() => Submenu() is not null);
        var reset = Submenu()!;
        reset.IsSubMenuOpen = true;
        await driver.WaitForAsync(() => FindResetItem(driver) is not null);
        FindResetItem(driver)!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        return await driver.WaitForDialogAsync<ConfirmDialog>();
    }

    private static bool IsTarget(Control container) => container.DataContext is HistoryRow { Subject: "Add notes" };

    private static MenuItem? FindResetItem(WindowDriver driver) =>
        driver.Window.GetVisualDescendants().OfType<MenuItem>().SingleOrDefault(item => Equals(item.Header, "Reset main to here"))
            ?.Items.OfType<MenuItem>().SingleOrDefault(item => Equals(item.Header, "Hard, discard changes…"));

    private static Button ButtonOf(Window dialog, string text) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, text));

    private static IReadOnlyList<string> TextsOf(Window dialog) =>
        dialog.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text ?? string.Empty).ToList();

    private static string ReadFile(TempRepo repo) => File.ReadAllText(Path.Combine(repo.RepoPath, "notes.txt"));
}
