using Avalonia.Controls;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class EmptyStateWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task EmptyState_OpensARecentRepository_AndRemovesAFailedOne()
    {
        using var repo = new TempRepo();
        repo.WriteFile("a.txt", "first");
        repo.Commit("Add a file");
        await app.RunAsync(async driver =>
        {
            var viewModel = driver.ViewModel;
            await driver.OpenAsync(repo, commits: 1);
            await driver.WaitForIdleAsync();
            viewModel.CloseTab(driver.Tab);
            var list = driver.Find<ListBox>("RecentList");
            await driver.WaitForAsync(() => list.IsEffectivelyVisible && list.GetRealizedContainers().Any());
            Assert.Equal(Math.Max(180, driver.Window.Height * 0.4), list.MaxHeight);

            viewModel.FailedRepositories.Add(new FailedRepositoryItem(Path.Combine(repo.RepoPath, "gone"), false));
            viewModel.HasFailedRepositories = true;
            await driver.WaitForAsync(() => ButtonWith(driver, "Remove") is not null);
            WindowDriver.Click(ButtonWith(driver, "Remove")!);
            Assert.Empty(viewModel.FailedRepositories);

            driver.Window.UpdateLayout();
            WindowDriver.Click(list.GetRealizedContainers().First());
            await driver.WaitForAsync(() => viewModel.ActiveTab is { FirstLoad.IsCompleted: true });
            Assert.False(list.IsEffectivelyVisible);
        });
    }

    private static Button? ButtonWith(WindowDriver driver, string content) =>
        driver.Window.GetVisualDescendants().OfType<Button>()
            .SingleOrDefault(button => button.IsEffectivelyVisible && Equals(button.Content, content));
}
