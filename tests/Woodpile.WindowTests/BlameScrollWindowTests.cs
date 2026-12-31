using Avalonia.Controls;
using Avalonia.Input;
using Woodpile.App.Controls;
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

    private static string LongText(string name) =>
        string.Concat(Enumerable.Range(1, LineCount).Select(line => $"{name} {line}\n"));
}
