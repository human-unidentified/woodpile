using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Woodpile.App;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ShortcutHelpWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task BrowseTooltips_ExplainThePlatformShortcutsAndMainWindowModes() =>
        await app.RunAsync(driver =>
        {
            var browser = new RepoBrowserWindow();
            var filter = browser.FindControl<TextBox>("FilterBox")!;
            var contents = browser.FindControl<ToggleButton>("ContentsModeButton")!;
            var history = browser.FindControl<ToggleButton>("HistoryModeButton")!;
            var blame = browser.FindControl<ToggleButton>("BlameModeButton")!;
            Assert.Contains(Shortcuts.Format("Ctrl+P"), Assert.IsType<string>(ToolTip.GetTip(filter)), StringComparison.Ordinal);
            AssertModeTip(contents, "Ctrl+1", "Bottom");
            AssertModeTip(history, "Ctrl+2", "Right");
            AssertModeTip(blame, "Ctrl+3", "Off");
            return Task.CompletedTask;
        });

    [Fact]
    public async Task ShortcutDialog_WrapsLongKeyListsWithinTheirColumn() =>
        await app.RunAsync(async driver =>
        {
            var dialog = new KeyboardShortcutsDialog();
            dialog.Show(driver.Window);
            dialog.Width = dialog.MinWidth;
            dialog.Height = dialog.MinHeight;
            await driver.WaitForAsync(() => dialog.GetVisualDescendants().OfType<WrapPanel>()
                .Any(panel => panel.Children.Count > 3 && panel.Bounds.Width > 0));
            var panels = dialog.GetVisualDescendants().OfType<WrapPanel>()
                .Where(panel => panel.Children.Count > 3).ToList();
            Assert.NotEmpty(panels);
            Assert.All(panels, panel => Assert.All(panel.Children, child =>
                Assert.True(child.Bounds.Right <= panel.Bounds.Width + 0.1)));
            var labels = dialog.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToList();
            Assert.All(ShortcutCatalog.Groups, group => Assert.Contains(group, labels));
            dialog.Close();
        });

    private static void AssertModeTip(ToggleButton button, string shortcut, string mainWindowLayout)
    {
        var tip = Assert.IsType<string>(ToolTip.GetTip(button));
        Assert.Contains(Shortcuts.Format(shortcut), tip, StringComparison.Ordinal);
        Assert.Contains("main window", tip, StringComparison.Ordinal);
        Assert.Contains(mainWindowLayout, tip, StringComparison.Ordinal);
    }
}
