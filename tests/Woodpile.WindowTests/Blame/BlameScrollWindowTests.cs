using Avalonia.Controls;
using Avalonia.Input;
using Woodpile.App.Controls;
using Woodpile.App.Themes;
using Woodpile.App.Views;
using Woodpile.Git.Blame;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class BlameScrollWindowTests(HeadlessApp app)
{
    private const int LineCount = 200;

    [Fact]
    public async Task AnotherFileAndAReopen_StartAtTheTop_AReloadKeepsThePlace()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", LongText("a"));
        repo.WriteFile("b.txt", LongText("b"));
        repo.Commit("First");

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var control = driver.Find<BlameView>("BlameHost").FindControl<BlameViewControl>("BlameControl")!;
            var scroll = control.ScrollViewerForTests;

            async Task OpenAsync(string path)
            {
                await tab.OpenBlameAsync(new BlameTarget(path));
                await driver.WaitForAsync(() => tab.Blame.IsReady && control.IsEffectivelyVisible && scroll.Extent.Height > scroll.Viewport.Height);
            }

            async Task ScrollToEndAsync()
            {
                control.Focus();
                driver.Press(PhysicalKey.End);
                await driver.WaitForAsync(() => scroll.Offset.Y > 0);
            }

            await OpenAsync("a.txt");
            await ScrollToEndAsync();
            var place = scroll.Offset.Y;
            tab.Blame.IgnoreWhitespace = true;
            await driver.WaitForAsync(() => tab.Blame.IsReady && tab.Blame.CurrentLine == LineCount && scroll.Offset.Y == place);

            await OpenAsync("b.txt");
            Assert.Equal(0, scroll.Offset.Y);

            await ScrollToEndAsync();
            tab.LeaveBlame();
            await OpenAsync("b.txt");
            Assert.Equal(0, scroll.Offset.Y);
        });
    }

    [Fact]
    public async Task TheLastLine_ScrollsAboveTheHorizontalScrollBar()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", LongText("a") + new string('x', 2000) + "\n");
        repo.Commit("First");

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var control = driver.Find<BlameView>("BlameHost").FindControl<BlameViewControl>("BlameControl")!;
            var scroll = control.ScrollViewerForTests;
            await tab.OpenBlameAsync(new BlameTarget("a.txt"));
            await driver.WaitForAsync(() => tab.Blame.IsReady && control.HorizontalExtent > control.HorizontalViewport);
            var rows = (LineCount + 1) * MonoTextMetrics.RowHeight(control.DiffFontSize);
            var bar = UiTokens.Thickness("WpScrollBarGutter").Right;

            control.Focus();
            driver.Press(PhysicalKey.End);

            await driver.WaitForAsync(() => scroll.Offset.Y > 0);
            Assert.True(
                scroll.Offset.Y + scroll.Viewport.Height >= rows + bar - 0.5,
                $"offset {scroll.Offset.Y}, viewport {scroll.Viewport.Height}, rows {rows}");
        });
    }

    [Fact]
    public async Task Find_ScrollsSidewaysToTheMatch()
    {
        using var repo = new TempRepo();
        var longLine = new string('x', 2000) + "needle";
        repo.WriteFile("a.txt", "first\n" + longLine + "\n");
        repo.Commit("First");

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var control = driver.Find<BlameView>("BlameHost").FindControl<BlameViewControl>("BlameControl")!;
            await tab.OpenBlameAsync(new BlameTarget("a.txt"));
            await driver.WaitForAsync(() => tab.Blame.IsReady && control.HorizontalExtent > control.HorizontalViewport);

            tab.Blame.FindText = "needle";
            tab.Blame.Find(forward: true);

            await driver.WaitForAsync(() => control.IsCharacterVisible(2, 2000));
            Assert.True(control.HorizontalOffset > 0);
        });
    }

    [Fact]
    public async Task Find_BackToAShortLine_ShowsItsStart()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "needle\n" + new string('x', 2000) + "needle\n");
        repo.Commit("First");

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var control = driver.Find<BlameView>("BlameHost").FindControl<BlameViewControl>("BlameControl")!;
            await tab.OpenBlameAsync(new BlameTarget("a.txt"));
            await driver.WaitForAsync(() => tab.Blame.IsReady && control.HorizontalExtent > control.HorizontalViewport);
            tab.Blame.GoToLine(1);
            tab.Blame.FindText = "needle";
            tab.Blame.Find(forward: true);
            await driver.WaitForAsync(() => control.HorizontalOffset > 0);

            tab.Blame.Find(forward: true);

            await driver.WaitForAsync(() => tab.Blame.CurrentLine == 1 && control.IsCharacterVisible(1, 0));
        });
    }

    private static string LongText(string name) =>
        string.Concat(Enumerable.Range(1, LineCount).Select(line => $"{name} {line}\n"));
}
