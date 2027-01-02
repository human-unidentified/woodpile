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
            Assert.Equal(gesture, button.OverflowGesture);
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
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            var window = driver.Window;
            var toolbar = driver.Find<OverflowToolbar>("MainToolbar");
            var workspace = driver.Find<Grid>("WorkspaceGrid");
            var more = driver.Find<ToolbarButton>("MoreButton");
            var fileManager = driver.ViewModel.FileManagerLabel;
            window.Width = 1400;
            window.Height = 860;
            await driver.WaitForAsync(() => window.ClientSize.Width == 1400 && !more.IsVisible);
            var normal = ToolbarRects(driver);
            Assert.Equal(
                ["Commit", "Pull", "Push", "Fetch", "Browse", "Branch", "Merge", "Stash", "Worktree", "Tag", "Discard",
                    "Remote", "Terminal", fileManager, "Settings"],
                normal.Select(item => item.Label));
            AssertRow(driver, toolbar, normal);
            Assert.False(more.IsTabStop);
            Assert.True(normal[4].Rect.X - normal[3].Rect.Right > normal[1].Rect.X - normal[0].Rect.Right);
            Assert.True(normal[10].Rect.X - normal[9].Rect.Right > normal[9].Rect.X - normal[8].Rect.Right);
            var normalHeight = toolbar.Bounds.Height;
            var workspaceTop = workspace.TranslatePoint(default, window)?.Y;

            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            await driver.WaitForAsync(() => window.ClientSize.Width == window.MinWidth && more is { IsVisible: true, Bounds.Width: > 0 });
            var minimum = ToolbarRects(driver);
            Assert.Equal(normal.Take(11).Select(item => item.Label).Append("More"), minimum.Select(item => item.Label));
            AssertRow(driver, toolbar, minimum);
            Assert.Equal(normalHeight, toolbar.Bounds.Height);
            Assert.Equal(workspaceTop, workspace.TranslatePoint(default, window)?.Y);
            Assert.True(more.IsTabStop);
            Assert.All(normal.Skip(11), item => Assert.False(FindToolbarButton(driver, item.Label).IsTabStop));

            window.Width = 1400;
            await driver.WaitForAsync(() => window.ClientSize.Width == 1400 && !more.IsVisible);
            Assert.Equal(normal.Select(item => item.Label), ToolbarRects(driver).Select(item => item.Label));
            Assert.False(more.IsTabStop);
            Assert.All(normal.Skip(11), item => Assert.True(FindToolbarButton(driver, item.Label).IsTabStop));
        });
    }

    private static ToolbarButton FindToolbarButton(WindowDriver driver, string label) =>
        driver.Window.GetVisualDescendants().OfType<ToolbarButton>().Single(button => button.Label == label);

    private static List<(string Label, Rect Rect)> ToolbarRects(WindowDriver driver)
    {
        return driver.Window.GetVisualDescendants().OfType<ToolbarButton>()
            .Where(button => button.IsVisible)
            .Select(button =>
            {
                var origin = button.TranslatePoint(new Point(0, 0), driver.Window)
                    ?? throw new InvalidOperationException($"{button.Label} is not in the window.");
                return (button.Label ?? string.Empty, new Rect(origin, button.Bounds.Size));
            })
            .ToList();
    }

    private static void AssertRow(WindowDriver driver, OverflowToolbar toolbar, IReadOnlyList<(string Label, Rect Rect)> rects)
    {
        Assert.Single(rects.Select(item => item.Rect.Y).Distinct());
        var toolbarRight = toolbar.TranslatePoint(new Point(toolbar.Bounds.Width, 0), driver.Window)?.X;
        Assert.NotNull(toolbarRight);
        Assert.Equal(toolbarRight.Value, rects[^1].Rect.Right, precision: 1);
        foreach (var (label, rect) in rects)
        {
            Assert.True(rect.Width > 0 && rect.Height > 0, $"{label} has no size.");
            Assert.InRange(rect.X, 0, driver.Window.ClientSize.Width);
            Assert.InRange(rect.Right, 0, driver.Window.ClientSize.Width);
        }

        foreach (var (left, right) in rects.Zip(rects.Skip(1)))
        {
            Assert.True(left.Rect.Right <= right.Rect.X + 0.5, $"{left.Label} overlaps {right.Label}.");
        }
    }

    private static IClassicDesktopStyleApplicationLifetime Desktop() =>
        Assert.IsAssignableFrom<IClassicDesktopStyleApplicationLifetime>(Application.Current?.ApplicationLifetime);
}
