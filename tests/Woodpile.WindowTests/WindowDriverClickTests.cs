using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Trait("Category", "Integration")]
[Collection(HeadlessAppCollection.Name)]
public sealed class WindowDriverClickTests
{
    [Fact]
    public async Task Click_WhenAnotherElementCoversTheTarget_FailsImmediatelyWithBothElements()
    {
        using var app = new HeadlessApp();
        await app.RunAsync(async driver =>
        {
            using var repo = new TempRepo();
            repo.WriteFile("a.txt", "one");
            repo.Commit("First");
            await driver.OpenAsync(repo, commits: 1);
            driver.Window.UpdateLayout();

            var button = driver.Window.GetVisualDescendants().OfType<Button>()
                .First(candidate => candidate.IsEffectivelyVisible && candidate.Bounds.Width > 0 && candidate.Bounds.Height > 0);
            var root = driver.Find<Grid>("RootGrid");
            var overlay = new Border { Name = "TestOverlay", Background = Brushes.Red };
            Grid.SetRowSpan(overlay, Math.Max(1, root.RowDefinitions.Count));
            Grid.SetColumnSpan(overlay, Math.Max(1, root.ColumnDefinitions.Count));
            root.Children.Add(overlay);
            try
            {
                driver.Window.UpdateLayout();
                var error = Assert.ThrowsAny<Exception>(() => WindowDriver.Click(button));

                Assert.Contains($"Expected click target {WindowDriver.Describe(button)}", error.Message);
                Assert.Contains("but under the point is Border 'TestOverlay'", error.Message);
            }
            finally
            {
                root.Children.Remove(overlay);
            }
        });
    }
}
