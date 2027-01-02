using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class LostFoundWindowTests(HeadlessApp app)
{
    private static readonly LostCommit Commit = new(
        new string('a', 40), DateTimeOffset.Now, new string('x', 300), 1, IsStash: false, "main: commit: " + new string('y', 300));

    private static readonly LostCommit Stash = new(
        new string('b', 40), DateTimeOffset.Now, "On main: my work", 2, IsStash: true, Source: null);

    [Fact]
    public async Task Menu_ListsTheLostCommit_AndEnterClosesTheWindow()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one");
        repo.Commit("Add a file");
        repo.WriteFile("a.txt", "two");
        repo.Commit("Lost work");
        repo.Run("reset", "--hard", "HEAD~1");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            var item = driver.Window.GetLogicalDescendants().OfType<MenuItem>().Single(candidate => candidate.Header as string == "_Lost & found…");

            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            var dialog = await driver.WaitForDialogAsync<LostFoundDialog>();
            await driver.WaitForAsync(() => FindButton(dialog, "Close").IsFocused && HasText(dialog, "Lost work"));
            Assert.False(FindButton(dialog, "Restore as branch…").IsEnabled);

            WindowDriver.Press(dialog, PhysicalKey.Enter);
            await driver.WaitForAsync(() => !dialog.IsVisible);
        });
    }

    [Fact]
    public async Task Sections_ShowTheirRowsAndActions()
    {
        await app.RunAsync(async driver =>
        {
            var lost = new TaskCompletionSource<LostFoundList?>();
            var snapshot = new WorktreeSnapshot(
                "refs/woodpile/snapshots/20270102-030405", new string('c', 40), new string('d', 40), DateTimeOffset.Now, "main", SnapshotKind.Auto, 3, []);
            var dialog = new LostFoundDialog(new LostFoundDialogRequest(null, [], [snapshot], "Finish the merge first.", _ => lost.Task));
            dialog.Width = dialog.MinWidth;
            dialog.Height = dialog.MinHeight;
            var result = dialog.ShowDialog<LostFoundDialogResult?>(driver.Window);
            await driver.WaitForDialogAsync<LostFoundDialog>();
            await driver.WaitForAsync(() => HasText(dialog, "Searching the repository…"));

            lost.SetResult(new LostFoundList([Commit], 7, [Stash], 1, IsIncomplete: false));
            await driver.WaitForAsync(() => Rows(dialog).Any(row => row.Bounds.Height > 0));
            var row = Rows(dialog).Single();
            Assert.Contains(Commit.Subject, AutomationProperties.GetName(row));
            Assert.Contains(Texts(dialog), text => text.EndsWith("The list shows the newest 1 of 7.", StringComparison.Ordinal));
            var cells = row.GetVisualDescendants().OfType<TextBlock>()
                .Select(block => (Left: block.TranslatePoint(default, row)!.Value.X, block.Bounds.Width))
                .ToList();
            for (var i = 1; i < cells.Count; i++)
            {
                Assert.True(cells[i - 1].Left + cells[i - 1].Width <= cells[i].Left);
            }

            Assert.True(cells[^1].Left + cells[^1].Width <= row.Bounds.Width);

            await SelectSectionAsync("Backups");
            Assert.True(HasText(dialog, "Could not read the backups. Details are in the log file."));
            await SelectSectionAsync("Snapshots");
            List(dialog).SelectedIndex = 0;
            Assert.False(FindButton(dialog, "Restore").IsEnabled);
            Assert.Equal("Finish the merge first.", ToolTip.GetTip(FindButton(dialog, "Restore")));
            Assert.True(FindButton(dialog, "Delete").IsEnabled);
            await SelectSectionAsync("Lost stashes");
            Assert.False(FindButton(dialog, "Delete").IsVisible);
            List(dialog).SelectedIndex = 0;
            WindowDriver.ClickAtOnce(FindButton(dialog, "Restore as stash…"));
            Assert.Equal(new LostFoundDialogResult(Lost: Stash), await result);

            async Task SelectSectionAsync(string name)
            {
                var button = dialog.GetVisualDescendants().OfType<ToggleButton>().Single(candidate => candidate.Content as string == name);
                WindowDriver.ClickAtOnce(button);
                await driver.WaitForAsync(() => AutomationProperties.GetName(List(dialog)) == name);
            }
        });
    }

    [Fact]
    public async Task Close_DuringTheSearch_CancelsIt()
    {
        await app.RunAsync(async driver =>
        {
            var token = CancellationToken.None;
            var dialog = new LostFoundDialog(new LostFoundDialogRequest([], [], [], null, async cancellationToken =>
            {
                token = cancellationToken;
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return null;
            }));
            var result = dialog.ShowDialog<LostFoundDialogResult?>(driver.Window);
            await driver.WaitForDialogAsync<LostFoundDialog>();

            dialog.Close(null);

            Assert.Null(await result);
            Assert.True(token.IsCancellationRequested);
        });
    }

    [Fact]
    public async Task RestoreBranch_StartsOnCancel_AndEnterCreatesNothing()
    {
        await app.RunAsync(async driver =>
        {
            var dialog = new RestoreBranchDialog(new RestoreBranchDialogRequest(
                Commit, "recovered/aaaaaaa", ["main"], (_, _) => Task.FromResult(true)));
            var result = dialog.ShowDialog<string?>(driver.Window);
            await driver.WaitForDialogAsync<RestoreBranchDialog>();
            await driver.WaitForAsync(() => FindButton(dialog, "Cancel").IsFocused && FindButton(dialog, "Create branch").IsEnabled);

            WindowDriver.Press(dialog, PhysicalKey.Enter);

            Assert.Null(await result);
        });
    }

    private static ListBox List(Window dialog) => dialog.GetVisualDescendants().OfType<ListBox>().Single();

    private static IEnumerable<ListBoxItem> Rows(Window dialog) => dialog.GetVisualDescendants().OfType<ListBoxItem>();

    private static IEnumerable<string> Texts(Window dialog) =>
        dialog.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? string.Empty);

    private static bool HasText(Window dialog, string text) => Texts(dialog).Contains(text);

    private static Button FindButton(Window dialog, string text) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == text);
}
