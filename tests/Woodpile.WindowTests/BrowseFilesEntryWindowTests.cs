using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Woodpile.App;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class BrowseFilesEntryWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task BrowseButton_IsDisabledWithoutTab_AndMenuAndShortcutStay()
    {
        await app.RunAsync(driver =>
        {
            var button = FindToolbarButton(driver, "Browse");
            Assert.False(button.IsEffectivelyEnabled);
            Assert.Equal("Browse", AutomationProperties.GetName(button));
            var tip = Assert.IsType<string>(ToolTip.GetTip(button));
            Assert.Contains("Browse files", tip, StringComparison.Ordinal);
            Assert.Contains(Shortcuts.Format("Shortcut: Ctrl+Shift+E"), tip, StringComparison.Ordinal);

            var menu = driver.Find<Menu>("MainMenu");
            var item = menu.GetLogicalDescendants().OfType<MenuItem>()
                .Single(item => item.Header as string == "_Browse files");
            var gesture = Assert.IsType<KeyGesture>(item.InputGesture);
            Assert.Equal(Key.E, gesture.Key);
            Assert.True(gesture.KeyModifiers.HasFlag(KeyModifiers.Shift));
            Assert.True(gesture.KeyModifiers.HasFlag(KeyModifiers.Control) || gesture.KeyModifiers.HasFlag(KeyModifiers.Meta));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task BrowseButton_OpensTheBrowserWindow()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "hello\n");
        repo.Commit("First");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            var button = FindToolbarButton(driver, "Browse");
            await driver.WaitForAsync(() => button.IsEffectivelyEnabled);
            WindowDriver.Click(button);
            RepoBrowserWindow? browser = null;
            await driver.WaitForAsync(() =>
            {
                browser = Desktop().Windows.OfType<RepoBrowserWindow>().SingleOrDefault();
                return browser is { IsActive: true };
            });
            Assert.StartsWith("Browse: ", browser!.Title, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ToolbarButtons_FitAtNormalAndMinimumWidth()
    {
        await app.RunAsync(driver =>
        {
            var window = driver.Window;
            window.Width = 1400;
            window.Height = 860;
            window.UpdateLayout();
            var normal = ToolbarRects(driver);
            Assert.Contains(normal, item => item.Label == "Browse");
            Assert.All(normal, item => Assert.True(item.Rect.Width > 0 && item.Rect.Height > 0,
                $"{item.Label} has no size at normal width."));
            AssertNoOverlap(normal);
            Assert.Single(normal.Select(item => item.Rect.Y).Distinct());

            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.UpdateLayout();
            var minimum = ToolbarRects(driver);
            foreach (var item in minimum)
            {
                Assert.True(item.Rect.X >= -0.5, $"{item.Label} starts left of the window.");
                Assert.True(item.Rect.Right <= window.ClientSize.Width + 0.5,
                    $"{item.Label} ends at {item.Rect.Right:F1}, past the window width {window.ClientSize.Width:F1}.");
            }

            AssertNoOverlap(minimum);
            return Task.CompletedTask;
        });
    }

    private static ToolbarButton FindToolbarButton(WindowDriver driver, string label) =>
        driver.Window.GetVisualDescendants().OfType<ToolbarButton>().Single(button => button.Label == label);

    private static List<(string Label, Rect Rect)> ToolbarRects(WindowDriver driver)
    {
        var buttons = driver.Window.GetVisualDescendants().OfType<ToolbarButton>().ToList();
        Assert.All(buttons, button => Assert.True(button.IsEffectivelyVisible, $"{button.Label} is hidden."));
        return buttons
            .Select(button =>
            {
                var origin = button.TranslatePoint(new Point(0, 0), driver.Window)
                    ?? throw new InvalidOperationException($"{button.Label} is not in the window.");
                return (button.Label ?? string.Empty, new Rect(origin, button.Bounds.Size));
            })
            .ToList();
    }

    private static void AssertNoOverlap(IReadOnlyList<(string Label, Rect Rect)> rects)
    {
        for (var i = 0; i < rects.Count; i++)
        {
            for (var j = i + 1; j < rects.Count; j++)
            {
                var (first, a) = rects[i];
                var (second, b) = rects[j];
                var apart = a.Right <= b.X + 0.5 || b.Right <= a.X + 0.5
                    || a.Bottom <= b.Y + 0.5 || b.Bottom <= a.Y + 0.5;
                Assert.True(apart, $"{first} and {second} overlap at the minimum window width.");
            }
        }
    }

    private static IClassicDesktopStyleApplicationLifetime Desktop() =>
        Assert.IsAssignableFrom<IClassicDesktopStyleApplicationLifetime>(Application.Current?.ApplicationLifetime);
}
