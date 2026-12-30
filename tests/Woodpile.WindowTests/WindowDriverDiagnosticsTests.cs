using Avalonia.Controls;
using Avalonia.VisualTree;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Trait("Category", "Integration")]
[Collection(HeadlessAppCollection.Name)]
public sealed class WindowDriverDiagnosticsTests
{
    [Fact]
    public async Task Diagnostics_IncludeFocusSelectedCommitAndRecentGitCommands()
    {
        using var app = new HeadlessApp();
        await app.RunAsync(async driver =>
        {
            using var repo = new TempRepo();
            repo.WriteFile("a.txt", "one");
            repo.Commit("First");
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.Window.UpdateLayout();
            var button = driver.Window.GetVisualDescendants().OfType<Button>()
                .First(candidate => candidate.IsEffectivelyVisible && candidate.Bounds.Width > 0 && candidate.Bounds.Height > 0);
            Assert.True(button.Focus());

            var text = driver.Diagnostics();

            Assert.Contains("Focused: Button", text);
            Assert.Contains($"Selected commit: {tab.CommitDetails.SelectedCommit!.Sha} 'First'", text);
            Assert.Contains("Recent git commands:", text);
            Assert.Contains(
                text.Split(Environment.NewLine),
                line => line.Contains(" | git ", StringComparison.Ordinal));
        });
    }
}
