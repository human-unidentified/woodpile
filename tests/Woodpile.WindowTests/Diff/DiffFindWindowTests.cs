using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Git.Model;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DiffFindWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task ChangesSearch_NavigatesAndClosesWithoutLosingSelection()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", string.Join('\n', Enumerable.Range(0, 100).Select(i => $"line {i}")) + "\n");
        repo.Commit("Add file");
        repo.WriteFile("a.txt", string.Join('\n', Enumerable.Range(0, 100).Select(i => i is 10 or 90 ? "needle needle" : $"line {i}")) + "\n");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.ShowWorkspace(changes: true);
            await driver.WaitForAsync(() => tab.UnstagedChanges.Count == 1);
            tab.SetSelectedChanges([tab.UnstagedChanges[0]], tab.UnstagedChanges[0]);
            var view = driver.Find<DiffViewControl>("ChangesDiffView");
            await driver.WaitForAsync(() => view.HasDrawnItsLines);
            var canvas = view.GetVisualDescendants().OfType<Control>().Single(c => c.GetType().Name == "DiffCanvas");
            canvas.Focus();
            driver.Press(PhysicalKey.ArrowDown);
            var selection = view.SelectedLineIndexes.ToArray();
            Assert.NotEmpty(selection);
            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier);
            var bar = view.GetVisualDescendants().OfType<DiffFindBar>().Single();
            var box = bar.FindControl<TextBox>("FindBox")!;
            var status = bar.FindControl<TextBlock>("FindStatus")!;
            Assert.True(bar.IsVisible);
            await driver.WaitForAsync(() => box.IsFocused);
            box.Text = "needle";
            await driver.WaitForAsync(() => status.Text == "1 of 4");
            driver.Press(PhysicalKey.Enter);
            Assert.Equal("2 of 4", status.Text);
            driver.Press(PhysicalKey.Enter, RawInputModifiers.Shift);
            Assert.Equal("1 of 4", status.Text);
            driver.Press(PhysicalKey.F3);
            Assert.Equal("2 of 4", status.Text);
            driver.Press(PhysicalKey.F3, RawInputModifiers.Shift);
            Assert.Equal("1 of 4", status.Text);
            canvas.Focus();
            driver.Press(PhysicalKey.F3);
            Assert.Equal("2 of 4", status.Text);
            box.Focus();
            driver.Press(PhysicalKey.Escape);
            Assert.False(bar.IsVisible);
            Assert.True(canvas.IsFocused);
            Assert.True(tab.IsChangesView);
            Assert.Equal(selection, view.SelectedLineIndexes);
        });
    }

    [Fact]
    public async Task CommitDiffSearch_LeavesHistoryOpen()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "first\n");
        repo.Commit("Add file");
        repo.WriteFile("a.txt", "second\n");
        repo.Commit("Edit file");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            await tab.SelectCommitByShaAsync(repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
            var pane = driver.Find<DiffPane>("DiffGrid");
            var view = pane.FindControl<DiffViewControl>("DiffView")!;
            await driver.WaitForAsync(() => view.HasDrawnItsLines);
            var canvas = view.GetVisualDescendants().OfType<Control>().Single(c => c.GetType().Name == "DiffCanvas");
            canvas.Focus();
            driver.Press(PhysicalKey.F, WindowDriver.PlatformModifier);
            var bar = view.GetVisualDescendants().OfType<DiffFindBar>().Single();
            var box = bar.FindControl<TextBox>("FindBox")!;
            await driver.WaitForAsync(() => box.IsFocused);
            box.Text = "second";
            await driver.WaitForAsync(() => bar.FindControl<TextBlock>("FindStatus")!.Text == "1 of 1");
            Assert.False(tab.IsChangesView);
        });
    }

    [Theory]
    [InlineData(DiffViewMode.Inline)]
    [InlineData(DiffViewMode.SideBySide)]
    public async Task SearchRefreshesWhenLinesChange(DiffViewMode mode) => await app.RunAsync(async driver =>
    {
        var view = new DiffViewControl { Mode = mode, Lines = [new DiffLine(DiffLineKind.Context, 1, 1, "one one")] };
        var window = new Window { Width = 600, Height = 300, Content = view };
        window.Show(driver.Window);
        view.OpenFind();
        var bar = view.GetVisualDescendants().OfType<DiffFindBar>().Single();
        var box = bar.FindControl<TextBox>("FindBox")!;
        var status = bar.FindControl<TextBlock>("FindStatus")!;
        box.Text = "one";
        await driver.WaitForAsync(() => status.Text == "1 of 2");
        await driver.WaitForAsync(() => view.DrawnFindMarks.Count == (mode == DiffViewMode.Inline ? 2 : 4));
        view.Lines = [new DiffLine(DiffLineKind.Added, null, 1, "one")];
        await driver.WaitForAsync(() => status.Text == "1 of 1");
        window.Close();
    });

    [Theory]
    [InlineData(DiffViewMode.Inline, false)]
    [InlineData(DiffViewMode.SideBySide, true)]
    public async Task SearchScrollsToMatchesAndWraps(DiffViewMode mode, bool compact) => await app.RunAsync(async driver =>
    {
        var lines = Enumerable.Range(1, 100)
            .Select(i => new DiffLine(DiffLineKind.Context, i, i, i is 2 or 90 ? "needle" : "other"))
            .ToArray();
        var view = new DiffViewControl { Mode = mode, CompactLineHeight = compact, Lines = lines };
        var window = new Window { Width = 600, Height = 220, Content = view };
        window.Show(driver.Window);
        var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single();
        await driver.WaitForAsync(() => scroll.Extent.Height > scroll.Viewport.Height);
        view.OpenFind();
        var bar = view.GetVisualDescendants().OfType<DiffFindBar>().Single();
        var box = bar.FindControl<TextBox>("FindBox")!;
        var status = bar.FindControl<TextBlock>("FindStatus")!;
        await driver.WaitForAsync(() => box.IsFocused);
        box.Text = "needle";
        await driver.WaitForAsync(() => status.Text == "1 of 2");
        WindowDriver.Press(window, PhysicalKey.Enter);
        Assert.Equal("2 of 2", status.Text);
        Assert.True(scroll.Offset.Y > 0);
        var offset = scroll.Offset.Y;
        view.Lines = lines.ToArray();
        Assert.Equal(offset, scroll.Offset.Y);
        Assert.Equal("2 of 2", status.Text);
        WindowDriver.Press(window, PhysicalKey.Enter);
        Assert.Equal("1 of 2", status.Text);
        Assert.True(scroll.Offset.Y < view.RowTop(2));
        window.Close();
    });

    [Theory]
    [InlineData(220, "a")]
    [InlineData(600, "a long search string that does not fit in the field")]
    public async Task SearchControlsFitTheDiffWidth(double width, string text) => await app.RunAsync(async driver =>
    {
        var view = new DiffViewControl { Lines = [new DiffLine(DiffLineKind.Context, 1, 1, text)] };
        var window = new Window { Width = width, Height = 220, Content = view };
        window.Show(driver.Window);
        view.OpenFind();
        var bar = view.GetVisualDescendants().OfType<DiffFindBar>().Single();
        var box = bar.FindControl<TextBox>("FindBox")!;
        var status = bar.FindControl<TextBlock>("FindStatus")!;
        var close = bar.FindControl<Button>("CloseButton")!;
        await driver.WaitForAsync(() => box.IsFocused);
        box.Text = text;
        await driver.WaitForAsync(() => status.Text == "1 of 1");
        Assert.True(box.Bounds.Width > 0);
        Assert.True(close.Bounds.Right <= bar.Bounds.Width);
        window.Close();
    });
}
