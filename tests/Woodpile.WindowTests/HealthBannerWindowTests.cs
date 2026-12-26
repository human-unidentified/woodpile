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
    public async Task SlowStatusNotice_DoesNotMoveTheChangesList()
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
            await driver.WaitForAsync(() => list.IsEffectivelyVisible && list.GetRealizedContainers().Any());
            var row = list.GetRealizedContainers().Single();
            driver.Window.UpdateLayout();
            var before = WindowDriver.CenterOf(row);

            const string text = "Git status takes 900 ms";
            tab.HealthBannerText = text;
            tab.IsHealthSuggestion = true;
            tab.IsHealthBannerVisible = true;
            await driver.WaitForAsync(() => driver.Window.GetVisualDescendants().OfType<TextBlock>()
                .Any(block => block.Text == text && block.IsEffectivelyVisible && block.Bounds.Width > 0));
            driver.Window.UpdateLayout();

            Assert.Equal(before, WindowDriver.CenterOf(row));
        });
    }
}
