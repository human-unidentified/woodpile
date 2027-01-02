using Avalonia;
using Avalonia.Controls;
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
public sealed class SnapshotsWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Menu_OpensTheEmptyList_AndEnterClosesIt()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "one");
        repo.Commit("Add a file");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            var item = driver.Window.GetLogicalDescendants().OfType<MenuItem>().Single(candidate => candidate.Header as string == "Sna_pshots…");

            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            var dialog = await driver.WaitForDialogAsync<SnapshotsDialog>();
            await driver.WaitForAsync(() => FindButton(dialog, "Close").IsFocused);
            Assert.True(FindButton(dialog, "Close").IsDefault);
            Assert.False(FindButton(dialog, "Restore").IsEnabled);
            Assert.False(FindButton(dialog, "Delete").IsEnabled);
            Assert.False(FindButton(dialog, "Delete old…").IsEnabled);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "No snapshots yet." && block.IsEffectivelyVisible);

            WindowDriver.Press(dialog, PhysicalKey.Enter);
            await driver.WaitForAsync(() => !dialog.IsVisible);
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Finish the merge first.")]
    public async Task Selection_TurnsTheActionsOn_AndALongBranchStaysInItsColumn(string? blocked)
    {
        await app.RunAsync(async driver =>
        {
            var snapshot = new WorktreeSnapshot(
                "refs/woodpile/snapshots/20270102-030405",
                new string('a', 40),
                new string('b', 40),
                DateTimeOffset.Now,
                "feature/" + new string('x', 300),
                SnapshotKind.Auto,
                3,
                ["big.bin"]);
            var dialog = new SnapshotsDialog(new SnapshotsDialogRequest([snapshot], [], blocked, "Saved a snapshot with 3 files."));
            dialog.Width = dialog.MinWidth;
            var result = dialog.ShowDialog<SnapshotsDialogResult?>(driver.Window);
            await driver.WaitForDialogAsync<SnapshotsDialog>();
            await driver.WaitForAsync(() => dialog.GetVisualDescendants().OfType<ListBoxItem>().Any(row => row.Bounds.Height > 0));
            var row = dialog.GetVisualDescendants().OfType<ListBoxItem>().Single();
            var cells = row.GetVisualDescendants().OfType<TextBlock>()
                .Select(block => (Left: block.TranslatePoint(default, row)!.Value.X, block.Bounds.Width))
                .ToList();
            Assert.Equal(5, cells.Count);
            for (var i = 1; i < cells.Count; i++)
            {
                Assert.True(cells[i - 1].Left + cells[i - 1].Width <= cells[i].Left);
            }

            Assert.True(cells[^1].Left + cells[^1].Width <= row.Bounds.Width);

            dialog.GetVisualDescendants().OfType<ListBox>().Single().SelectedIndex = 0;
            Assert.Equal(blocked is null, FindButton(dialog, "Restore").IsEnabled);
            Assert.Equal(blocked, ToolTip.GetTip(FindButton(dialog, "Restore")));
            WindowDriver.ClickAtOnce(FindButton(dialog, blocked is null ? "Restore" : "Delete"));

            Assert.Equal(
                new SnapshotsDialogResult(blocked is null ? SnapshotActionKind.Restore : SnapshotActionKind.Delete, snapshot),
                await result);
        });
    }

    private static Button FindButton(Window dialog, string text) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == text);
}
