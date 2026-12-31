using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CommandLogWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task CommandLog_OpensAboveTheStatusBar_CopiesTheSelectedRow_AndCloses()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "first");
        repo.Commit("Add a file");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            await driver.WaitForIdleAsync();
            var list = driver.Find<ListBox>("CommandLogList");
            var copy = driver.Find<Button>("CopyCommandButton");
            Assert.False(list.IsEffectivelyVisible);

            WindowDriver.Click(ButtonWith(driver, driver.ViewModel.CommandLogButtonText));
            await driver.WaitForAsync(() => list.IsEffectivelyVisible && list.GetRealizedContainers().Any());
            Assert.False(copy.IsEnabled);
            var panel = list.FindAncestorOfType<Border>(includeSelf: false)!;
            Assert.Equal(new Thickness(0, 1, 0, 0), panel.BorderThickness);
            Assert.True(panel.TranslatePoint(default, driver.Window)!.Value.Y < WindowDriver.CenterOf(driver.Find<Button>("BranchButton")).Y);

            var row = list.GetRealizedContainers().First();
            var item = Assert.IsType<CommandLogItem>(row.DataContext);
            WindowDriver.Click(row);
            await driver.WaitForAsync(() => copy.IsEnabled);
            driver.Press(PhysicalKey.C, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            Assert.Equal(item.RowText, await driver.Window.Clipboard!.TryGetTextAsync());
            WindowDriver.Click(copy);
            Assert.Equal(item.CopyText, await driver.Window.Clipboard!.TryGetTextAsync());

            WindowDriver.Click(ButtonWith(driver, "Close"));
            await driver.WaitForAsync(() => !list.IsEffectivelyVisible);
        });
    }

    private static Button ButtonWith(WindowDriver driver, string content) =>
        driver.Window.GetVisualDescendants().OfType<Button>()
            .Single(button => button.IsEffectivelyVisible && Equals(button.Content, content));
}
