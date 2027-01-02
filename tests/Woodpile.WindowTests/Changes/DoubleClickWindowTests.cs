using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DoubleClickWindowTests(HeadlessApp app)
{
    [Theory]
    [InlineData("Push", "Push")]
    [InlineData("Pull", "Pull")]
    [InlineData("Branch", "Branch")]
    [InlineData("Tag", "Tag")]
    [InlineData("Worktree", "Worktree")]
    [InlineData("Discard", "Discard")]
    [InlineData("Push", "Fetch")]
    public async Task TwoQuickClicks_OpenOneDialog(string first, string second)
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "first");
        repo.Commit("Add a file");
        repo.WriteFile("a.txt", "changed");
        // Inside ".git", so the folder goes away with the repository.
        var remote = Path.Combine(repo.RepoPath, ".git", "remote.git");
        repo.Run("init", "--bare", "--quiet", remote);
        repo.Run("remote", "add", "origin", remote);

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            await driver.WaitForAsync(() => tab.ChangesCount == 1);
            var opened = 0;
            using var openings = Window.WindowOpenedEvent.AddClassHandler<DialogBase>((_, _) => opened++);
            await driver.WaitForAsync(() => Button(first).IsEffectivelyEnabled && Button(second).IsEffectivelyEnabled);

            WindowDriver.ClickAtOnce(Button(first));
            WindowDriver.ClickAtOnce(Button(second));

            await driver.WaitForAsync(() => opened > 0);
            // The second command would read the same data as the first one. These reads start later, so they end later.
            for (var read = 0; read < 3; read++)
            {
                await tab.RefreshStatusAsync();
                await tab.GetRemotesAsync();
                await tab.GetLocalBranchNamesAsync();
                await tab.ResolveRemoteAsync();
            }

            Assert.Equal(1, opened);
            WindowDriver.Press(await driver.WaitForDialogAsync<DialogBase>(), PhysicalKey.Escape);
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);

            WindowDriver.Click(Button(first));
            await driver.WaitForAsync(() => opened == 2);
            WindowDriver.Press(await driver.WaitForDialogAsync<DialogBase>(), PhysicalKey.Escape);
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);

            ToolbarButton Button(string label) => ToolbarButtonOf(driver, label);
        });
    }

    [Fact]
    public async Task TwoQuickDeleteKeys_OnAFileThatChanged_AskOnce_AndTheNextQuestionsOpen()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "first");
        repo.Commit("Add a file");
        repo.WriteFile("a.txt", "changed");

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            var list = driver.Find<ListBox>("UnstagedChangesList");
            await driver.WaitForAsync(() => list.GetRealizedContainers().Count(IsRow) == 1);
            WindowDriver.Click(list.GetRealizedContainers().Single(IsRow));
            await driver.WaitForAsync(() => tab.ChangesDiffLines?.Any(line => line.Text == "changed") == true);
            // No refresh comes before the key.
            tab.SetRefreshMode(RefreshMode.Paused);
            repo.WriteFile("a.txt", "important work");
            var opened = 0;
            using var openings = Window.WindowOpenedEvent.AddClassHandler<DialogBase>((_, _) => opened++);

            // Two key events in one step of the UI thread, for the same reason as in ClickAtOnce.
            var row = (Control)driver.Window.FocusManager!.GetFocusedElement()!;
            row.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete });
            row.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete });

            var question = await driver.WaitForDialogAsync<ConfirmDialog>();
            Assert.Contains(
                question.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == "a.txt changed after you looked at it. The diff now shows the new content.");
            await driver.WaitForAsync(() => tab.ChangesDiffLines?.Any(line => line.Text == "important work") == true);
            Assert.Equal(1, opened);
            WindowDriver.Press(question, PhysicalKey.Escape);
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);

            driver.Press(PhysicalKey.Delete);
            question = await driver.WaitForDialogAsync<ConfirmDialog>();
            question.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Discard"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await driver.WaitForAsync(() => tab.ChangesCount == 0);

            WindowDriver.Click(ToolbarButtonOf(driver, "Tag"));
            await driver.WaitForAsync(() => opened == 3);
        });

        Assert.Equal("first", File.ReadAllText(Path.Combine(repo.RepoPath, "a.txt")));

        static bool IsRow(Control container) => container.DataContext is ChangeFileRow { File.Path: "a.txt" };
    }

    private static ToolbarButton ToolbarButtonOf(WindowDriver driver, string label) =>
        driver.Window.GetVisualDescendants().OfType<ToolbarButton>().Single(button => button.Label == label);
}
