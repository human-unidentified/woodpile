using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Woodpile.App;
using Woodpile.App.Controls;
using Woodpile.App.Views;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class OverflowToolbarWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task MoreUsesCurrentLabelsIconsAndAvailability()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            var more = await AtMinimumWidthAsync(driver);
            var flyout = Assert.IsType<MenuFlyout>(more.Flyout);
            WindowDriver.Click(more);
            await driver.WaitForAsync(() => flyout.IsOpen);
            var items = flyout.Items.OfType<MenuItem>().ToArray();
            Assert.Equal(["Remote", "Terminal", driver.ViewModel.FileManagerLabel, "Settings"], Headers(items));
            Assert.All(items.Take(3), item =>
            {
                Assert.False(item.IsEffectivelyEnabled);
                Assert.True(ToolTip.GetShowOnDisabled(item));
                Assert.Contains("Open a repository", Assert.IsType<string>(ToolTip.GetTip(item)), StringComparison.Ordinal);
            });
            Assert.True(items[^1].IsEffectivelyEnabled);
            flyout.Hide();

            await driver.OpenAsync(repo, commits: 1);
            items = OpenMore(more).Items.OfType<MenuItem>().ToArray();
            var buttons = driver.Find<OverflowToolbar>("MainToolbar").GetVisualDescendants().OfType<ToolbarButton>();
            foreach (var item in items)
            {
                var button = buttons.Single(button => Equals(button.Label, item.Header));
                Assert.True(item.IsEffectivelyEnabled);
                Assert.Equal(ToolTip.GetTip(button), ToolTip.GetTip(item));
                Assert.Same(button.Icon, Assert.IsType<StrokeIcon>(item.Icon).Data);
            }

            items[^1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            (await driver.WaitForDialogAsync<SettingsDialog>()).Close();
        });
    }

    [Fact]
    public async Task KeyboardOpensNavigatesAndClosesMore()
    {
        using var repo = HistoryRepo.Create(1);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            var more = await AtMinimumWidthAsync(driver);
            var flyout = Assert.IsType<MenuFlyout>(more.Flyout);
            var tag = driver.Find<OverflowToolbar>("MainToolbar").GetVisualDescendants().OfType<ToolbarButton>()
                .Single(button => button.Label == "Tag");
            Assert.True(tag.Focus());
            driver.Press(PhysicalKey.Tab);
            await driver.WaitForAsync(() => more.IsFocused);
            driver.Press(PhysicalKey.Enter);
            await PressMenuKeyAsync(driver, flyout, PhysicalKey.Escape);
            await driver.WaitForAsync(() => !flyout.IsOpen && more.IsFocused,
                () => $"Open: {flyout.IsOpen}, focus: {driver.Window.FocusManager?.GetFocusedElement()}");

            driver.Press(PhysicalKey.Space);
            await PressMenuKeyAsync(driver, flyout, PhysicalKey.ArrowUp);
            var items = flyout.Items.OfType<MenuItem>().ToArray();
            await driver.WaitForAsync(() => items[^1].IsFocused);
            await PressMenuKeyAsync(driver, flyout, PhysicalKey.ArrowUp);
            await driver.WaitForAsync(() => items[^2].IsFocused);
            await PressMenuKeyAsync(driver, flyout, PhysicalKey.ArrowDown);
            await driver.WaitForAsync(() => items[^1].IsFocused);
            await PressMenuKeyAsync(driver, flyout, PhysicalKey.Enter);
            (await driver.WaitForDialogAsync<SettingsDialog>()).Close();
            await driver.WaitForAsync(() => !flyout.IsOpen && more.IsFocused);
        });
    }

    [Fact]
    public async Task LargerFontMovesTheTrailingActionsWithoutClipping()
    {
        await app.RunAsync(async driver =>
        {
            var more = await AtMinimumWidthAsync(driver);
            var toolbar = driver.Find<OverflowToolbar>("MainToolbar");
            var buttons = toolbar.GetVisualDescendants().OfType<ToolbarButton>().ToArray();
            var labels = buttons.Take(11).Select(button => button.Label).ToArray();

            string?[] CheckAtSize(double size)
            {
                SetToolbarFont(driver, size);
                var visible = buttons.Where(button => button.IsVisible).ToArray();
                var visibleLabels = visible.Select(button => button.Label).ToArray();
                Assert.InRange(visible.Length, 5, 12);
                Assert.Equal(labels.Take(visible.Length - 1).Append("More"), visibleLabels);
                Assert.All(buttons, button => Assert.Equal(button.IsVisible, button.IsTabStop));
                var rects = visible.Select(button =>
                    new Rect(button.TranslatePoint(default, toolbar)!.Value, button.Bounds.Size)).ToArray();
                Assert.Single(rects.Select(rect => rect.Y).Distinct());
                Assert.All(rects, rect =>
                {
                    Assert.True(rect.Width > 0);
                    Assert.InRange(rect.X, 0, toolbar.Bounds.Width);
                    Assert.InRange(rect.Right, 0, toolbar.Bounds.Width);
                });
                Assert.All(rects.Zip(rects.Skip(1)), pair => Assert.True(pair.First.Right <= pair.Second.X + 0.5));

                var flyout = OpenMore(more);
                var hidden = buttons.Where(button => !button.IsVisible).ToArray();
                Assert.Equal(hidden.Select(button => button.Label), Headers(flyout.Items.OfType<MenuItem>()));
                Assert.Equal(visible.Length < 12 ? 1 : 0, flyout.Items.OfType<Separator>().Count());
                if (!driver.Find<ToolbarButton>("BrowseButton").IsVisible)
                {
                    var browse = flyout.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Browse"));
                    Assert.Equal(new KeyGesture(Key.E, Shortcuts.PlatformModifier | KeyModifiers.Shift), browse.InputGesture);
                }

                if (visible.Length < 12)
                {
                    var discard = flyout.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Discard"));
                    Assert.Contains("Nothing to discard", Assert.IsType<string>(ToolTip.GetTip(discard)), StringComparison.Ordinal);
                }

                flyout.Hide();
                return visibleLabels;
            }

            var medium = CheckAtSize(16);
            CheckAtSize(24);
            var large = CheckAtSize(28);
            Assert.True(large.Length < medium.Length);
            Assert.Equal(medium, CheckAtSize(16));
            Assert.Equal(labels.Append("More"), CheckAtSize(12));
        });
    }

    [Fact]
    public async Task PullMenuAndBrowse_ShowTheGesturesOfTheMainMenu()
    {
        await app.RunAsync(driver =>
        {
            var menuItems = driver.Find<Menu>("MainMenu").GetLogicalDescendants().OfType<MenuItem>().ToArray();
            KeyGesture GestureOf(string header) =>
                Assert.IsType<KeyGesture>(menuItems.Single(item => item.Header as string == header).InputGesture);
            var flyout = Assert.IsType<MenuFlyout>(driver.Find<Button>("PullMenuButton").Flyout);
            var flyoutItems = flyout.Items.OfType<MenuItem>().ToArray();

            Assert.Equal(GestureOf("_Pull…"), flyoutItems[0].InputGesture);
            Assert.Equal(GestureOf("Update _all branches"), flyoutItems[1].InputGesture);
            Assert.Equal(GestureOf("_Browse files"), driver.Find<ToolbarButton>("BrowseButton").OverflowGesture);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task TagFromMoreTargetsHeadWhenAnOlderCommitIsSelected()
    {
        using var repo = HistoryRepo.Create(2);
        var olderSha = repo.Run("rev-parse", "HEAD^").StandardOutput.Trim();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            await tab.SelectCommitByShaAsync(olderSha);
            await driver.WaitForAsync(() => tab.CommitDetails.SelectedCommit?.Sha == olderSha);
            var more = await AtMinimumWidthAsync(driver);
            SetToolbarFont(driver, 28);
            var tag = OpenMore(more).Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Tag"));
            tag.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var dialog = await driver.WaitForDialogAsync<NewTagDialog>();
            var captions = dialog.GetVisualDescendants().OfType<TextBlock>()
                .SelectMany(text => text.Inlines?.OfType<Run>() ?? []).Select(run => run.Text ?? "").ToArray();
            Assert.Contains(captions, text => text.Contains(HistoryRepo.Subject(2), StringComparison.Ordinal));
            Assert.DoesNotContain(captions, text => text.Contains(HistoryRepo.Subject(1), StringComparison.Ordinal));
            dialog.Close();
        });
    }

    private static async Task<ToolbarButton> AtMinimumWidthAsync(WindowDriver driver)
    {
        driver.Window.Width = driver.Window.MinWidth;
        driver.Window.Height = driver.Window.MinHeight;
        var more = driver.Find<ToolbarButton>("MoreButton");
        await driver.WaitForAsync(() => driver.Window.ClientSize.Width == driver.Window.MinWidth
            && more is { IsVisible: true, Bounds.Width: > 0 });
        return more;
    }

    private static void SetToolbarFont(WindowDriver driver, double size)
    {
        Application.Current!.Resources["UiFont12"] = size;
        driver.Window.UpdateLayout();
    }

    private static MenuFlyout OpenMore(ToolbarButton more)
    {
        Assert.True(more.IsVisible);
        var flyout = Assert.IsType<MenuFlyout>(more.Flyout);
        flyout.ShowAt(more);
        Assert.True(flyout.IsOpen);
        return flyout;
    }

    private static async Task PressMenuKeyAsync(WindowDriver driver, MenuFlyout flyout, PhysicalKey key)
    {
        TopLevel? target = null;
        await driver.WaitForAsync(() => flyout.IsOpen
            && flyout.Items.OfType<MenuItem>().FirstOrDefault() is { } first
            && (target = TopLevel.GetTopLevel(first)) is not null);
        Assert.NotNull(target);
        target.KeyPressQwerty(key, RawInputModifiers.None);
        if (flyout.IsOpen)
        {
            target.KeyReleaseQwerty(key, RawInputModifiers.None);
        }
    }

    private static IEnumerable<string?> Headers(IEnumerable<MenuItem> items) => items.Select(item => item.Header as string);
}
