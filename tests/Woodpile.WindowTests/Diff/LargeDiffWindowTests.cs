using Avalonia.Controls;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class LargeDiffWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task ShowAnyway_InTheStashDialog_ShowsTheWholeDiff()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "base\n");
        repo.Commit("Base");
        repo.WriteFile("file.txt", string.Concat(Enumerable.Repeat(new string('x', 1000) + "\n", 4500)));
        repo.Run("stash", "push", "-m", "Large");

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            await driver.WaitForAsync(() => tab.Stashes.Count == 1, () => $"{tab.Stashes.Count} stashes");
            driver.ViewModel.SidebarStashExpanded = true;
            Button? Stash() => driver.Window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => ReferenceEquals(button.DataContext, tab.Stashes[0]));
            await driver.WaitForAsync(() => Stash() is { IsEffectivelyVisible: true, Bounds.Width: > 0 });
            WindowDriver.ClickAtOnce(Stash()!);

            var dialog = await driver.WaitForDialogAsync<DiffPreviewDialog>();
            var view = dialog.GetVisualDescendants().OfType<DiffViewControl>().Single();
            var notice = dialog.GetVisualDescendants().OfType<LargeDiffNotice>().Single();
            await driver.WaitForAsync(() => notice.IsEffectivelyVisible);
            Assert.Contains(view.Lines!, LargeDiffState.IsLargeLine);

            WindowDriver.Click(notice.GetVisualDescendants().OfType<Button>().Single());

            await driver.WaitForAsync(() => view.Lines is { Count: > 4000 });
            await driver.WaitForAsync(() => !notice.IsEffectivelyVisible);

            dialog.Close();
            await driver.WaitForAsync(() => driver.Window.OwnedWindows.Count == 0);
        });
    }
}
