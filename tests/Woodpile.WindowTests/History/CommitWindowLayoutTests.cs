using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;
using static Woodpile.WindowTests.CommitWindowTests;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CommitWindowLayoutTests(HeadlessApp app)
{
    [Fact]
    public async Task FilesSplitter_HasALineAndKeepsTheDiffWidth()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            var window = await OpenAsync(driver, tab, Row(tab, 0));
            var list = window.FindControl<Border>("FilesBorder")!;
            Assert.Equal(1, list.BorderThickness.Right);

            DragBy(window.FindControl<GridSplitter>("FilesSplitter")!, new Vector(2000, 0));
            await driver.WaitForIdleAsync();

            Assert.True(window.FindControl<DiffPane>("DiffHost")!.Bounds.Width >= 359.5);
            Assert.True(list.Bounds.Width > 400, $"{list.Bounds.Width}");
        });
    }

    [Fact]
    public async Task FilesHeader_IsLevelWithTheDiffHeader()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            var window = await OpenAsync(driver, tab, Row(tab, 0));
            var files = window.FindControl<Border>("FilesHeader")!;
            var diff = window.FindControl<DiffPane>("DiffHost")!.FindControl<Border>("Header")!;
            bool Level() => Math.Abs(Bottom(files, window) - Bottom(diff, window)) < 0.5;
            await driver.WaitForAsync(Level, () => $"{Bottom(files, window)} {Bottom(diff, window)}");

            await ResizeAsync(driver, window, window.MinWidth, window.MinHeight);

            await driver.WaitForAsync(Level, () => $"{Bottom(files, window)} {Bottom(diff, window)}");
            Assert.Equal("2", window.FindControl<TextBlock>("FilesCount")!.Text);
        });
    }

    [Fact]
    public async Task HeaderSplitter_ResizesSavesAndResets()
    {
        using var repo = CreateRepo(bodyLines: 40);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            var window = await OpenAsync(driver, tab, Row(tab, 0));
            var header = window.FindControl<Border>("HeaderBorder")!;
            var splitter = window.FindControl<GridSplitter>("HeaderSplitter")!;
            await driver.WaitForIdleAsync();
            var auto = header.Bounds.Height;
            Assert.True(auto <= window.ClientSize.Height * 0.45 + 1, $"{auto}");

            DragBy(splitter, new Vector(0, -60));
            await driver.WaitForIdleAsync();
            var dragged = header.Bounds.Height;
            Assert.True(dragged < auto, $"{dragged} {auto}");

            window.Close();
            await driver.WaitForAsync(() => CommitWindowTests.Windows().Count == 0);
            var second = await OpenAsync(driver, tab, Row(tab, 0));
            await driver.WaitForIdleAsync();
            header = second.FindControl<Border>("HeaderBorder")!;
            Assert.Equal(dragged, header.Bounds.Height, 1.0);

            var target = second.FindControl<GridSplitter>("HeaderSplitter")!;
            WindowDriver.Click(target, times: 2);
            await driver.WaitForIdleAsync();
            Assert.Equal(auto, header.Bounds.Height, 1.0);
        });
    }

    [Theory]
    [InlineData("FilesSplitter", 2, double.NaN)]
    [InlineData("HeaderSplitter", double.NaN, 2)]
    public async Task HoveredSplitter_ShowsALineAndKeepsTheLayout(string name, double width, double height)
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            var window = await OpenAsync(driver, tab, Row(tab, 0));
            await driver.WaitForIdleAsync();
            var splitter = window.FindControl<GridSplitter>(name)!;
            var line = splitter.GetVisualDescendants().OfType<Rectangle>().Single();
            var diff = window.FindControl<DiffPane>("DiffHost")!;
            var before = diff.Bounds;
            Assert.False(line.IsVisible);

            window.MouseMove(WindowDriver.CenterOf(splitter));
            await driver.WaitForIdleAsync();

            Assert.True(line.IsVisible);
            Assert.Equal(width, line.Width);
            Assert.Equal(height, line.Height);
            Assert.Equal(before, diff.Bounds);
        });
    }

    [Fact]
    public async Task NoBody_DisablesTheHeaderSplitter()
    {
        using var repo = CreateRepo(bodyLines: 0);
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            var window = await OpenAsync(driver, tab, Row(tab, 0));

            Assert.False(window.FindControl<GridSplitter>("HeaderSplitter")!.IsEffectivelyEnabled);
            Assert.Equal(1, window.FindControl<Border>("HeaderBorder")!.BorderThickness.Bottom);
        });
    }

    [Fact]
    public async Task MergeCommit_ShowsBothParents()
    {
        using var repo = CreateMergeRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 5);

            var window = await OpenAsync(driver, tab, Row(tab, 0));

            await driver.WaitForAsync(() => ParentButtons(window).Count == 2);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ShowInHistory_SelectsTheCommitOrItsParent(bool parent)
    {
        using var repo = CreateMergeRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 5);
            var window = await OpenAsync(driver, tab, Row(tab, 0));
            await driver.WaitForAsync(() => ParentButtons(window).Count == 2);
            tab.ShowWorkspace(changes: true);
            var expected = parent
                ? ((SidebarRefItem)ParentButtons(window)[1].DataContext!).Sha
                : Row(tab, 0).Sha;

            WindowDriver.Click(parent ? ParentButtons(window)[1] : window.FindControl<Button>("ShowInHistoryButton")!);

            await driver.WaitForAsync(() => !tab.IsChangesView && tab.CommitDetails.SelectedCommit?.Sha == expected);
        });
    }

    [Fact]
    public async Task Open_FocusesTheFirstFile()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 3);
            var window = await OpenAsync(driver, tab, Row(tab, 0));
            var files = window.FindControl<ListBox>("FilesList")!;
            await driver.WaitForAsync(() => window.FocusManager!.GetFocusedElement() is ListBoxItem);

            WindowDriver.Press(window, PhysicalKey.ArrowDown);

            await driver.WaitForAsync(() => files.SelectedIndex == 1, () => $"{files.SelectedIndex}");
        });
    }

    private static void DragBy(Control splitter, Vector by) =>
        WindowDriver.Drag(splitter, () => WindowDriver.CenterOf(splitter) + by);

    private static TempRepo CreateMergeRepo()
    {
        var repo = CreateRepo();
        repo.Run("checkout", "-b", "side", "HEAD~1");
        repo.WriteFile("c.txt", "side\n");
        repo.Commit("Side");
        repo.Run("checkout", "-");
        repo.Run("merge", "--no-ff", "-m", "Merge side", "side");
        return repo;
    }

    private static List<Button> ParentButtons(CommitWindow window) =>
        window.FindControl<DockPanel>("ParentsRow")!.GetVisualDescendants().OfType<Button>().ToList();

    private static double Bottom(Control control, Window window) =>
        control.TranslatePoint(new Point(0, control.Bounds.Height), window)!.Value.Y;

    private static async Task ResizeAsync(WindowDriver driver, Window window, double width, double height)
    {
        window.Width = width;
        window.Height = height;
        await driver.WaitForAsync(() => window.ClientSize == new Size(width, height), () => $"{window.ClientSize}");
        window.UpdateLayout();
    }

    private static TempRepo CreateRepo(int bodyLines = 1)
    {
        var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.WriteFile("b.txt", "one\n");
        repo.Commit("Base");
        repo.WriteFile("a.txt", "two\n");
        repo.Commit("Between");
        repo.WriteFile("a.txt", "three\n");
        repo.WriteFile("b.txt", "three\n");
        var body = string.Join('\n', Enumerable.Repeat("A line of the body.", bodyLines));
        repo.Commit("Change the files\n\n" + body);
        return repo;
    }
}
