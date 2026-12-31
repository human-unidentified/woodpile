using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DiffPaneHeaderWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task NarrowPane_MovesTheButtonsUnderTheFileName()
    {
        using var repo = new TempRepo();
        const string path = "a-long-folder-name/another-long-folder-name/file.txt";
        repo.WriteFile(path, "text\n");
        repo.Commit("Add a file");
        await app.RunAsync(async driver =>
        {
            var window = driver.Window;
            await driver.OpenAsync(repo, commits: 1);
            var pane = driver.Find<DiffPane>("DiffGrid");
            var blame = pane.FindControl<Button>("BlameButton")!;
            await driver.WaitForAsync(() => pane.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == path));
            var title = pane.GetVisualDescendants().OfType<TextBlock>().First(text => text.Text == path);
            window.Width = 1600;
            driver.Press(PhysicalKey.Digit3, WindowDriver.PlatformModifier);
            await driver.WaitForAsync(() => title.Bounds.Width > 0 && Top(blame) < title.Bounds.Height + Top(title));

            window.Width = window.MinWidth;
            driver.Press(PhysicalKey.Digit2, WindowDriver.PlatformModifier);

            await driver.WaitForAsync(
                () => Top(blame) >= Top(title) + title.Bounds.Height && title.Bounds.Width >= 200,
                () => $"title {title.Bounds}, Blame top {Top(blame)}");

            double Top(Control control) => control.TranslatePoint(default, pane)!.Value.Y;
        });
    }
}
