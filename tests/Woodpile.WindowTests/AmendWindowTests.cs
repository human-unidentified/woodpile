using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AmendWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task AmendBox_WithoutCommits_IsOffAndSaysWhy()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "new");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 0);
            var amend = await FindAmendBoxAsync(driver);

            Assert.False(amend.IsEffectivelyEnabled);
            Assert.Equal("The repository has no commits yet.", ToolTip.GetTip(amend));
        });
    }

    [Fact]
    public async Task AmendBox_OnANewOrphanBranch_IsClearedAndOff()
    {
        using var repo = HistoryRepo.Create(1);
        repo.WriteFile("new.txt", "new");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var amend = await FindAmendBoxAsync(driver);
            Assert.StartsWith("Replaces the last commit", (string?)ToolTip.GetTip(amend));
            WindowDriver.Click(amend);
            await driver.WaitForAsync(() => tab.Amend);

            repo.Run("checkout", "--quiet", "--orphan", "empty");
            await tab.ShowCurrentStatusAsync();

            Assert.False(tab.Amend);
            Assert.False(amend.IsEffectivelyEnabled);
        });
    }

    private static async Task<CheckBox> FindAmendBoxAsync(WindowDriver driver)
    {
        driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
        var amend = driver.Window.GetVisualDescendants().OfType<CheckBox>().Single(box => box.Content is "Amend");
        await driver.WaitForAsync(() => driver.Tab.ChangesCount > 0 && amend.IsEffectivelyVisible && amend.Bounds.Width > 0);
        return amend;
    }
}
