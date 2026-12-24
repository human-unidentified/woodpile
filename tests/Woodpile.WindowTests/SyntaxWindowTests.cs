using Avalonia.VisualTree;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SyntaxWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task CommitDiff_GetsSyntaxColors_InlineAndSideBySide()
    {
        using var repo = CreateRepo();
        repo.Commit("Change a line");
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var view = driver.Find<DiffPane>("DiffGrid").GetVisualDescendants().OfType<DiffViewControl>().Single();

            await tab.SelectCommitByShaAsync(repo.Run("rev-parse", "HEAD").StandardOutput.Trim());

            // One context row, one removed row and one added row.
            await driver.WaitForAsync(() => view.ColoredTextCount == 3, () => $"{view.ColoredTextCount} colored texts");
            driver.ViewModel.SetDiffMode(DiffViewMode.SideBySide);
            // The context row is on both sides.
            await driver.WaitForAsync(() => view.ColoredTextCount == 4, () => $"{view.ColoredTextCount} colored texts");
        });
    }

    [Fact]
    public async Task CommitDiff_IsNotReadAgain_ByAnotherViewThemeTabPageOrRefresh()
    {
        using var repo = CreateRepo();
        repo.Commit("Change a line");
        using var other = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 2);
            var view = driver.Find<DiffPane>("DiffGrid").GetVisualDescendants().OfType<DiffViewControl>().Single();
            await tab.SelectCommitByShaAsync(repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
            await driver.WaitForAsync(() => view.ColoredTextCount == 3, () => $"{view.ColoredTextCount} colored texts");

            // One batch check and two blobs.
            Assert.Equal(3, ColorGitCalls());

            driver.ViewModel.SetDiffMode(DiffViewMode.SideBySide);
            await driver.WaitForAsync(() => view.ColoredTextCount == 4);
            driver.ViewModel.SetTheme("Dark");
            driver.ViewModel.SetTheme("Light");
            tab.ShowWorkspace(changes: true);
            tab.ShowWorkspace(changes: false);
            await driver.OpenAsync(other, commits: 1);
            driver.ViewModel.ActiveTab = tab;
            await driver.WaitForAsync(() => view.ColoredTextCount == 4, () => $"{view.ColoredTextCount} colored texts");
            await tab.RefreshInfoAsync();
            await driver.WaitForIdleAsync();
            await driver.WaitForAsync(() => view.ColoredTextCount == 4, () => $"{view.ColoredTextCount} colored texts");

            // A late request would still wait here, and then show in the log.
            await driver.WaitForAsync(() => driver.ViewModel.IsSyntaxIdle);
            Assert.Equal(3, ColorGitCalls());
        });
    }

    // The commit diff stays under the Changes overlay. It must not take the place of the diff on top.
    [Fact]
    public async Task ChangesDiff_GetsItsColors_WhenTheCommitDiffUnderItRendersAgain()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var commitView = driver.Find<DiffPane>("DiffGrid").GetVisualDescendants().OfType<DiffViewControl>().Single();
            var changesView = driver.Find<DiffViewControl>("ChangesDiffView");
            await tab.SelectCommitByShaAsync(repo.Run("rev-parse", "HEAD").StandardOutput.Trim());
            tab.ShowWorkspace(changes: true);
            await driver.WaitForAsync(() => tab.UnstagedChanges.Count == 1);
            tab.SetSelectedChanges([tab.UnstagedChanges[0]], tab.UnstagedChanges[0]);
            // The view on top asked for its colors when it drew the diff.
            await driver.WaitForAsync(() => tab.ChangesDiffLines is not null && changesView.HasDrawnItsLines);

            // Only the commit diff follows the mode, so only the covered view renders again.
            driver.ViewModel.SetDiffMode(DiffViewMode.SideBySide);

            await driver.WaitForAsync(() => changesView.ColoredTextCount == 3, () => $"{changesView.ColoredTextCount} colored texts");
            Assert.True(commitView.IsCovered);

            // The added file of the first commit has two rows.
            tab.ShowWorkspace(changes: false);
            await driver.WaitForAsync(() => commitView.ColoredTextCount == 2, () => $"{commitView.ColoredTextCount} colored texts");
            driver.ViewModel.SetDiffMode(DiffViewMode.Inline);
        });
    }

    [Fact]
    public async Task ChangesDiff_GetsSyntaxColors()
    {
        using var repo = CreateRepo();
        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            tab.ShowWorkspace(changes: true);
            await driver.WaitForAsync(() => tab.UnstagedChanges.Count == 1);
            var view = driver.Find<DiffViewControl>("ChangesDiffView");

            tab.SetSelectedChanges([tab.UnstagedChanges[0]], tab.UnstagedChanges[0]);

            await driver.WaitForAsync(() => view.ColoredTextCount == 3, () => $"{view.ColoredTextCount} colored texts");
        });
    }

    // The command log of the app. Only the color loader runs these commands here.
    private static int ColorGitCalls() => Directory
        .EnumerateFiles(Path.Combine(HeadlessApp.ProfileFolder, "logs"))
        .SelectMany(File.ReadLines)
        .Count(line => line.Contains("cat-file", StringComparison.Ordinal));

    // The second line of the file has a change that is not committed.
    private static TempRepo CreateRepo()
    {
        var repo = new TempRepo();
        repo.WriteFile("a.cs", "int first = 1;\nint second = 2;\n");
        repo.Commit("Add a file");
        repo.WriteFile("a.cs", "int first = 1;\nint second = 3;\n");
        return repo;
    }
}
