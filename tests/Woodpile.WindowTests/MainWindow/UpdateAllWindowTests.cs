using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class UpdateAllWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task PullArrow_OpensTheMenuAndItsItemRunsTheCommand()
    {
        using var repo = CreateRepo(rebased: false);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 2);
            var arrow = driver.Find<Button>("PullMenuButton");
            var pull = driver.Window.GetVisualDescendants().OfType<ToolbarButton>().Single(item => item.Label == "Pull");
            await driver.WaitForAsync(() => arrow.IsEffectivelyEnabled);
            foreach (var (width, height) in new[] { (1400d, 860d), (driver.Window.MinWidth, driver.Window.MinHeight) })
            {
                driver.Window.Width = width;
                driver.Window.Height = height;
                await driver.WaitForAsync(() => driver.Window.ClientSize.Width == width);
                driver.Window.UpdateLayout();
                Assert.Equal(pull.Bounds.Height, arrow.Bounds.Height, 0.5);
                Assert.Equal(pull.Bounds.Y, arrow.Bounds.Y, 0.5);
                Assert.True(arrow.Bounds.X >= pull.Bounds.Right);
            }

            WindowDriver.Click(arrow);
            var flyout = Assert.IsType<MenuFlyout>(arrow.Flyout);
            await driver.WaitForAsync(() => flyout.IsOpen);
            var items = flyout.Items.OfType<MenuItem>().ToArray();
            Assert.Equal(["Pull…", "Update all branches", "Fetch all"], items.Select(item => item.Header));
            Assert.Equal(new KeyGesture(Key.U, Woodpile.App.Shortcuts.PlatformModifier | KeyModifiers.Shift), items[1].InputGesture);
            items[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            await driver.WaitForAsync(() => driver.ViewModel.StatusMessage.StartsWith("Update all: 1 updated", StringComparison.Ordinal));
            await driver.WaitForIdleAsync();
            Assert.False(driver.Tab.Progress.IsVisible);
        });

        Assert.Equal(Sha(repo, "origin/main"), Sha(repo, "main"));
    }

    [Theory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Space)]
    public async Task PullMenu_FromTheKeyboard_StartsAtTheLeftEdgeOfTheSplitButton(PhysicalKey key)
    {
        using var repo = CreateRepo(rebased: false);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 2);
            var arrow = driver.Find<Button>("PullMenuButton");
            var pull = driver.Window.GetVisualDescendants().OfType<ToolbarButton>().Single(item => item.Label == "Pull");
            await driver.WaitForAsync(() => arrow.IsEffectivelyEnabled);

            Assert.True(arrow.Focus(NavigationMethod.Tab));
            driver.Press(key);

            var flyout = Assert.IsType<MenuFlyout>(arrow.Flyout);
            var first = flyout.Items.OfType<MenuItem>().First();
            await driver.WaitForAsync(() => flyout.IsOpen && first.Bounds.Width > 0);
            var menu = first.FindAncestorOfType<MenuFlyoutPresenter>()!;
            var left = pull.PointToScreen(default);
            var actual = menu.PointToScreen(default);
            Assert.InRange(actual.X - left.X, -1, 1);
            Assert.True(actual.Y >= arrow.PointToScreen(new Point(0, arrow.Bounds.Height)).Y - 1);

            flyout.Hide();
        });
    }

    [Fact]
    public async Task PullSplitButton_LightsBothPartsOnHoverAndWhileTheMenuIsOpen()
    {
        using var repo = CreateRepo(rebased: false);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 2);
            var arrow = driver.Find<Button>("PullMenuButton");
            var pull = driver.Find<ToolbarButton>("PullButton");
            await driver.WaitForAsync(() => arrow.IsEffectivelyEnabled);
            driver.Window.UpdateLayout();
            var hover = driver.Window.FindResource(driver.Window.ActualThemeVariant, "WpHoverBrush");
            bool Lit(Button button) =>
                button.GetVisualDescendants().OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter").Background == hover;
            void PointAt(Visual target) => driver.Window.MouseMove(
                target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), driver.Window)!.Value);

            PointAt(arrow);
            await driver.WaitForAsync(() => Lit(pull) && Lit(arrow));
            PointAt(driver.Find<Menu>("MainMenu"));
            await driver.WaitForAsync(() => !Lit(pull) && !Lit(arrow));
            PointAt(pull);
            await driver.WaitForAsync(() => Lit(pull) && Lit(arrow));

            var flyout = (MenuFlyout)arrow.Flyout!;
            flyout.ShowAt(arrow);
            PointAt(driver.Find<Menu>("MainMenu"));
            await driver.WaitForAsync(() => flyout.IsOpen && !pull.IsPointerOver);
            Assert.True(Lit(pull) && Lit(arrow));
            flyout.Hide();
            await driver.WaitForAsync(() => !Lit(pull) && !Lit(arrow));
        });
    }

    [Fact]
    public async Task PullMenuArrow_IsWideEnough()
    {
        using var repo = CreateRepo(rebased: false);
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 2);
            var arrow = driver.Find<Button>("PullMenuButton");
            await driver.WaitForAsync(() => arrow.IsEffectivelyEnabled);
            foreach (var (width, height) in new[] { (1400d, 860d), (driver.Window.MinWidth, driver.Window.MinHeight) })
            {
                driver.Window.Width = width;
                driver.Window.Height = height;
                await driver.WaitForAsync(() => Math.Abs(driver.Window.ClientSize.Width - width) < 0.5);
                driver.Window.UpdateLayout();
                Assert.InRange(arrow.Bounds.Width, 16 * 1.2, 16 * 1.3);
                var arrowRight = arrow.TranslatePoint(new Point(arrow.Bounds.Width, 0), driver.Window)!.Value.X;
                Assert.True(arrowRight <= driver.Window.ClientSize.Width, $"{width}: arrow ends at {arrowRight}");
            }
        });
    }

    [Theory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Escape)]
    public async Task ResetQuestion_HasCancelAsDefault_AndTheKeyMovesNothing(PhysicalKey key)
    {
        using var repo = CreateRepo(rebased: true);
        var before = Sha(repo, "main");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 2);
            await driver.WaitForAsync(() => driver.ViewModel.CanRunCommands);
            driver.Press(PhysicalKey.U, WindowDriver.PlatformModifier | RawInputModifiers.Shift);

            var dialog = await driver.WaitForDialogAsync<ConfirmDialog>();
            var cancel = dialog.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault);
            Assert.Equal("Cancel", cancel.Content);
            await driver.WaitForAsync(() => cancel.IsFocused);
            WindowDriver.Press(dialog, key);

            await driver.WaitForAsync(() => driver.ViewModel.StatusMessage == "Update all cancelled");
            Assert.False(driver.Tab.Progress.IsVisible);
        });

        Assert.Equal(before, Sha(repo, "main"));
    }

    [Fact]
    public async Task LocalBranchesHeader_HasTheCommand_AndADivergedBranchKeepsTheReportOpen()
    {
        using var repo = CreateRepo(rebased: false);
        repo.Run("commit", "--quiet", "--allow-empty", "-m", "Own");
        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 3);
            await driver.WaitForAsync(() => driver.ViewModel.CanRunCommands);
            var header = driver.Window.GetVisualDescendants().OfType<SidebarSectionHeader>().Single(item => item.Title == "LOCAL BRANCHES");
            WindowDriver.Click(header, MouseButton.Right);
            var flyout = Assert.IsType<MenuFlyout>(header.ContextFlyout);
            await driver.WaitForAsync(() => flyout.IsOpen);
            var item = Assert.IsType<MenuItem>(Assert.Single(flyout.Items));
            Assert.Equal("Update all branches", item.Header);
            Assert.True(item.IsEffectivelyEnabled);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            flyout.Hide();

            await driver.WaitForAsync(() => driver.Tab.Progress is { IsRunning: false, KeepOpen: true });
            var log = driver.Find<TextBox>("ProgressLogBox");
            await driver.WaitForAsync(() => log.IsEffectivelyVisible);
            Assert.Contains("diverged, 1 own commit, update it manually", log.Text);
            Assert.True(driver.Find<Button>("ProgressCloseButton").IsEffectivelyVisible);
            Assert.False(driver.ViewModel.ShowFullOutput);
            driver.Press(PhysicalKey.Escape);
            await driver.WaitForAsync(() => !driver.Tab.Progress.IsVisible);
        });
    }

    /// <summary>Two commits on main. The remote inside ".git" is one commit ahead, or it has a rebased copy of the second commit.</summary>
    private static TempRepo CreateRepo(bool rebased)
    {
        var repo = HistoryRepo.Create(2);
        var remote = Path.Combine(repo.RepoPath, ".git", "remote.git");
        repo.Run("init", "--bare", "--quiet", remote);
        repo.Run("remote", "add", "origin", remote);
        repo.Run("push", "--quiet", "-u", "origin", "main");
        var main = Sha(repo, "main");
        if (rebased)
        {
            repo.Run("reset", "--quiet", "--hard", "HEAD^");
            repo.Run("commit", "--quiet", "--allow-empty", "-m", "New base");
            repo.Run("cherry-pick", main);
        }
        else
        {
            repo.WriteFile("remote.txt", "remote");
            repo.Commit("Remote");
        }

        repo.Run("push", "--quiet", "--force", "origin", "HEAD:main");
        repo.Run("reset", "--quiet", "--hard", main);
        repo.Run("update-ref", "refs/remotes/origin/main", main);
        return repo;
    }

    private static string Sha(TempRepo repo, string revision) => repo.Run("rev-parse", revision).StandardOutput.Trim();
}
