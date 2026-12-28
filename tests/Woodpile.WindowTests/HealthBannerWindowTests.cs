using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class HealthBannerWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task SlowStatusNotice_CoversAndMovesNothing_AndCloses()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "first");
        repo.Commit("Add a file");
        repo.WriteFile("a.txt", "changed");
        repo.WriteFile("b.txt", "new");
        repo.Run("add", "b.txt");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.Window.Width = driver.Window.MinWidth;
            driver.Window.Height = driver.Window.MinHeight;
            driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            var list = driver.Find<ListBox>("UnstagedChangesList");
            await driver.WaitForAsync(() => list.IsEffectivelyVisible && list.GetRealizedContainers().Any());
            var row = list.GetRealizedContainers().Single();
            // A disabled button gets no hit.
            tab.CommitMessage = "Add a second file";
            await driver.WaitForAsync(() => tab.CanCommit);
            driver.Window.UpdateLayout();
            var commit = driver.Window.GetVisualDescendants().OfType<Button>()
                .Single(button => button.IsEffectivelyVisible && button.Content as string == tab.CommitButtonText && button.Classes.Contains("primary"));
            var rowPlace = WindowDriver.CenterOf(row);
            var commitPlace = WindowDriver.CenterOf(commit);

            tab.Health.HealthBannerText = "Git status takes 900 ms";
            tab.Health.IsHealthSuggestion = true;
            tab.Health.IsHealthBannerVisible = true;
            var notice = driver.Find<Button>("SlowStatusButton");
            await driver.WaitForAsync(() => notice.IsEffectivelyVisible && notice.Bounds.Width > 0);
            driver.Window.UpdateLayout();

            Assert.Equal(rowPlace, WindowDriver.CenterOf(row));
            Assert.Equal(commitPlace, WindowDriver.CenterOf(commit));
            var hit = Assert.IsAssignableFrom<Visual>(driver.Window.InputHitTest(commitPlace));
            Assert.Contains(commit, hit.GetSelfAndVisualAncestors());

            var content = (Control)((Flyout)notice.Flyout!).Content!;
            notice.Flyout.ShowAt(notice);
            await driver.WaitForAsync(() => content.IsEffectivelyVisible);
            var close = content.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == "Close");
            Assert.True(close.IsEffectivelyVisible);

            WindowDriver.ClickAtOnce(close);

            Assert.False(tab.Health.IsHealthBannerVisible);
            await driver.WaitForAsync(() => !notice.Flyout.IsOpen);
        });
    }
}
